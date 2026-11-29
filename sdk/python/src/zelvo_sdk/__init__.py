"""The Python SDK of Zelvo's REST API (module 28, task X2).

The client generated from the OpenAPI document with Kiota, behind Zelvo's own transport: sign-in by
API key or OAuth client credentials (token refresh), the ``X-Zelvo-Tenant`` header, problem details
as :class:`ZelvoApiError`, ETags and If-Match, paging, rate-limit back-off, Standard Webhooks
verification and a client for the MCP server's tools.

Example::

    async with ZelvoClient(ZelvoClientOptions(base_url="https://servicedesk.example.ae", api_key=key)) as zelvo:
        incidents = await zelvo.v1.incidents.get()
"""

from .client import ZelvoClient, ZelvoClientCredentials, ZelvoClientOptions, ZelvoTransport
from .errors import ZelvoApiError
from .etags import ZelvoETag, if_match
from .mcp import ZelvoMcpClient
from .paging import MAX_PAGE_SIZE, all_pages
from .webhooks import verify_webhook

__all__ = [
    "MAX_PAGE_SIZE",
    "ZelvoApiError",
    "ZelvoClient",
    "ZelvoClientCredentials",
    "ZelvoClientOptions",
    "ZelvoETag",
    "ZelvoMcpClient",
    "ZelvoTransport",
    "all_pages",
    "if_match",
    "verify_webhook",
]
