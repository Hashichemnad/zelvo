"""The client: the generated Kiota client behind Zelvo's transport."""

from __future__ import annotations

import asyncio
import email.utils
import time
from dataclasses import dataclass
from typing import Any

import httpx
from kiota_abstractions.authentication.anonymous_authentication_provider import AnonymousAuthenticationProvider
from kiota_http.httpx_request_adapter import HttpxRequestAdapter

from .errors import ZelvoApiError
from .etags import record_etag
from .generated.zelvo_api_client import ZelvoApiClient
from .mcp import ZelvoMcpClient


@dataclass(frozen=True)
class ZelvoClientCredentials:
    """OAuth 2.0 client credentials of an integration (Settings → Integrations → OAuth client)."""

    token_url: str
    client_id: str
    client_secret: str


@dataclass(frozen=True)
class ZelvoClientOptions:
    """How to reach and sign in to a Zelvo installation."""

    base_url: str
    """The installation's address, for example ``https://servicedesk.example.ae``."""
    tenant: str | None = None
    """The tenant's slug (``X-Zelvo-Tenant``); leave out for the default tenant or its own host."""
    api_key: str | None = None
    """An API key (``zvk_…``), sent as ``X-Api-Key``."""
    client_credentials: ZelvoClientCredentials | None = None
    """OAuth client credentials, instead of an API key."""
    max_retries: int = 3
    """How often a request refused with 429 (or 503 with Retry-After) is sent again."""
    max_retry_delay: float = 60.0
    """The longest wait between retries, in seconds."""
    timeout: float = 100.0
    """Timeout of one request, in seconds."""
    transport: httpx.AsyncBaseTransport | None = None
    """Tests: the transport underneath (default ``httpx.AsyncHTTPTransport``)."""


def retry_delay(response: httpx.Response, attempt: int, maximum: float) -> float:
    """How long to wait before sending again: Retry-After, else RateLimit-Reset, else 1, 2, 4 … seconds."""
    wait: float | None = None
    after = response.headers.get("retry-after")
    if after is not None:
        try:
            wait = float(after)
        except ValueError:
            parsed = email.utils.parsedate_to_datetime(after) if after else None
            wait = parsed.timestamp() - time.time() if parsed else None
    elif response.headers.get("ratelimit-reset") is not None:
        try:
            wait = float(response.headers["ratelimit-reset"])
        except ValueError:
            wait = None
    if wait is None:
        wait = float(2**attempt)
    return min(max(0.0, wait), maximum)


class _Tokens:
    """Client-credentials tokens, fetched when needed and kept until a minute before they expire."""

    def __init__(self, credentials: ZelvoClientCredentials, transport: httpx.AsyncBaseTransport) -> None:
        self._credentials = credentials
        self._http = httpx.AsyncClient(transport=transport, follow_redirects=False)
        self._token: str | None = None
        self._expires = 0.0
        self._lock = asyncio.Lock()

    async def get(self) -> str:
        async with self._lock:
            if self._token and time.monotonic() < self._expires:
                return self._token
            response = await self._http.post(self._credentials.token_url, data={
                "grant_type": "client_credentials", "client_id": self._credentials.client_id, "client_secret": self._credentials.client_secret,
            })
            if response.is_error:
                raise ZelvoApiError.from_response(response, response.text)
            body = response.json()
            if not body.get("access_token"):
                raise RuntimeError("The token endpoint sent no access token.")
            self._token = body["access_token"]
            self._expires = time.monotonic() + max(10, int(body.get("expires_in", 300)) - 60)
            return self._token

    def invalidate(self) -> None:
        self._token = None

    async def aclose(self) -> None:
        await self._http.aclose()


class ZelvoTransport(httpx.AsyncBaseTransport):
    """Zelvo's transport: signs every request in, names the tenant, sends requests refused with 429
    (or 503 with Retry-After) again, refreshes a client-credentials token once after a 401, and raises
    :class:`ZelvoApiError` for every other refusal."""

    def __init__(self, options: ZelvoClientOptions) -> None:
        if not options.api_key and not options.client_credentials:
            raise ValueError("Give an API key or OAuth client credentials.")
        self._options = options
        self._inner = options.transport or httpx.AsyncHTTPTransport()
        self._tokens = _Tokens(options.client_credentials, self._inner) if options.client_credentials else None

    async def handle_async_request(self, request: httpx.Request) -> httpx.Response:
        body = await request.aread()
        refreshed = False
        attempt = 0
        while True:
            headers = httpx.Headers(request.headers)
            headers.pop("x-api-key", None)
            headers.pop("authorization", None)
            if self._options.api_key:
                headers["X-Api-Key"] = self._options.api_key
            elif self._tokens is not None:
                headers["Authorization"] = f"Bearer {await self._tokens.get()}"
            if self._options.tenant and "x-zelvo-tenant" not in headers:
                headers["X-Zelvo-Tenant"] = self._options.tenant
            sent = httpx.Request(request.method, request.url, headers=headers, content=body, extensions=request.extensions)
            response = await self._inner.handle_async_request(sent)
            if response.status_code == 401 and self._tokens is not None and not refreshed:
                refreshed = True
                self._tokens.invalidate()
                await response.aclose()
                continue
            retryable = response.status_code == 429 or (response.status_code == 503 and "retry-after" in response.headers)
            if retryable and attempt < self._options.max_retries:
                wait = retry_delay(response, attempt, self._options.max_retry_delay)
                await response.aclose()
                attempt += 1
                await asyncio.sleep(wait)
                continue
            if response.is_error:
                text = (await response.aread()).decode("utf-8", "replace")
                await response.aclose()
                raise ZelvoApiError.from_response(response, text)
            record_etag(response.headers)
            return response

    async def aclose(self) -> None:
        if self._tokens is not None:
            await self._tokens.aclose()
        await self._inner.aclose()


class ZelvoClient:
    """The SDK's entry point: ``api`` (every operation), ``v1`` (the REST API below ``/api/v1``) and ``mcp``.

    Use it with ``async with`` (or call :meth:`aclose`). Redirects are never followed (they would carry
    the key to another host)."""

    def __init__(self, options: ZelvoClientOptions) -> None:
        base_url = options.base_url.rstrip("/")
        self._http = httpx.AsyncClient(transport=ZelvoTransport(options), follow_redirects=False, timeout=options.timeout)
        adapter = HttpxRequestAdapter(AnonymousAuthenticationProvider(), http_client=self._http)
        self.api = ZelvoApiClient(adapter)
        # The generated client sets the address it was made with; this installation's wins.
        adapter.base_url = base_url
        self.mcp = ZelvoMcpClient(self._http, f"{base_url}/api/v1/mcp")

    @property
    def v1(self) -> Any:
        """The REST API below ``/api/v1``."""
        return self.api.api.v1

    async def aclose(self) -> None:
        await self._http.aclose()

    async def __aenter__(self) -> ZelvoClient:
        return self

    async def __aexit__(self, *exc: object) -> None:
        await self.aclose()
