"""Raise an incident with the Zelvo SDK (task X2).

Integrations raise incidents through the MCP server's create_incident tool (the integration is made
an AI agent in Settings → AI → MCP server; the change may wait for a person's approval there).
People raise them in the portal.

    ZELVO_URL=https://servicedesk.example.ae ZELVO_API_KEY=zvk_... ZELVO_REQUESTER_EMAIL=sara@example.ae python samples/raise_incident.py "Printer jammed"
"""

import asyncio
import os
import sys

from zelvo_sdk import ZelvoApiError, ZelvoClient, ZelvoClientOptions


async def main() -> int:
    options = ZelvoClientOptions(base_url=os.environ["ZELVO_URL"], tenant=os.environ.get("ZELVO_TENANT"), api_key=os.environ["ZELVO_API_KEY"])
    async with ZelvoClient(options) as zelvo:
        try:
            answer = await zelvo.mcp.call_tool("create_incident", {
                "title": sys.argv[1] if len(sys.argv) > 1 else "Raised with the Zelvo SDK", "description": "Sent by the Python sample.",
                "requesterEmail": os.environ["ZELVO_REQUESTER_EMAIL"], "impact": 2, "urgency": 2,
            })
        except ZelvoApiError as refused:
            print(f"Refused: {refused.code} {refused.title or ''} {refused.errors}", file=sys.stderr)
            return 1
    content = answer.get("content") or [{}]
    print(content[0].get("text") or answer)
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
