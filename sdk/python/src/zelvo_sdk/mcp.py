"""A small client of Zelvo's MCP server (``/api/v1/mcp``, Streamable HTTP, stateless)."""

from __future__ import annotations

import itertools
import json
from typing import Any

import httpx

from .errors import ZelvoApiError


class ZelvoMcpClient:
    """The tools the integration's AI agent may use, and calling one. Changes wait for a person's
    approval unless the administrator turned approval off for the tool."""

    def __init__(self, http: httpx.AsyncClient, endpoint: str) -> None:
        self._http = http
        self._endpoint = endpoint
        self._ids = itertools.count(1)

    async def list_tools(self) -> list[dict[str, Any]]:
        """The tools offered: ``{ name, description, inputSchema }`` each."""
        result = await self._call("tools/list", {})
        return list(result.get("tools") or [])

    async def call_tool(self, name: str, arguments: dict[str, Any] | None = None) -> dict[str, Any]:
        """Calls a tool; the result's ``content`` and ``isError`` as the server sent them."""
        return await self._call("tools/call", {"name": name, "arguments": arguments or {}})

    async def _call(self, method: str, params: dict[str, Any]) -> dict[str, Any]:
        response = await self._http.post(
            self._endpoint,
            json={"jsonrpc": "2.0", "id": next(self._ids), "method": method, "params": params},
            headers={"accept": "application/json, text/event-stream"},
        )
        answer = parse_mcp(response.text, response.headers.get("content-type"))
        if answer and isinstance(answer.get("error"), dict):
            raise ZelvoApiError(response.status_code, "mcp-error", answer["error"].get("message"), json.dumps(answer["error"]), {}, None)
        return dict((answer or {}).get("result") or {})


def parse_mcp(text: str, content_type: str | None) -> dict[str, Any] | None:
    """A JSON-RPC answer from JSON or Server-Sent Events (the last ``data:`` message with an id)."""

    def parse(value: str) -> dict[str, Any] | None:
        try:
            parsed = json.loads(value)
        except ValueError:
            return None
        return parsed if isinstance(parsed, dict) else None

    if content_type and content_type.startswith("text/event-stream"):
        last = None
        for line in text.split("\n"):
            if line.startswith("data:"):
                data = parse(line[5:].strip())
                if data and "id" in data:
                    last = data
        return last
    return parse(text)
