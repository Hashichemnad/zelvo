"""Follow a service request until it is resolved or closed (task X2).

    ZELVO_URL=... ZELVO_API_KEY=... python samples/follow_request.py <service request id>
"""

import asyncio
import os
import sys
import uuid

from zelvo_sdk import ZelvoClient, ZelvoClientOptions


async def main() -> None:
    options = ZelvoClientOptions(base_url=os.environ["ZELVO_URL"], tenant=os.environ.get("ZELVO_TENANT"), api_key=os.environ["ZELVO_API_KEY"])
    async with ZelvoClient(options) as zelvo:
        while True:
            request = await zelvo.v1.service_requests.by_id(uuid.UUID(sys.argv[1])).get()
            step = request.steps[request.current_step].name.en if request.current_step is not None and request.steps else None
            print(f"{request.number}: {request.state}" + (f", step {step}" if step else ""))
            if str(request.state) in ("TicketState.Resolved", "TicketState.Closed", "Resolved", "Closed"):
                return
            await asyncio.sleep(30)


if __name__ == "__main__":
    asyncio.run(main())
