"""Receive Zelvo's webhooks and check each signature first (task X2).

    ZELVO_WEBHOOK_SECRET=whsec_... python samples/receive_webhook.py 8090
"""

import os
import sys
from http.server import BaseHTTPRequestHandler, HTTPServer

from zelvo_sdk import verify_webhook

SECRET = os.environ["ZELVO_WEBHOOK_SECRET"]


class Receiver(BaseHTTPRequestHandler):
    def do_POST(self) -> None:  # noqa: N802 (http.server's name)
        body = self.rfile.read(int(self.headers.get("content-length", "0")))
        genuine = verify_webhook(SECRET, self.headers.get("webhook-id"), self.headers.get("webhook-timestamp"), self.headers.get("webhook-signature"), body)
        self.send_response(200 if genuine else 401)
        self.end_headers()
        # Only the event's name and size, with line breaks removed: a sender must not be able to forge log lines.
        event = (self.headers.get("zelvo-event") or "").replace("\r", "").replace("\n", "")
        print(f"{event}: {len(body)} bytes" if genuine else "Refused a delivery whose signature does not match.")


if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 8090
    print(f"Waiting for webhooks on http://localhost:{port}/ (put HTTPS in front of it for a real installation).")
    HTTPServer(("localhost", port), Receiver).serve_forever()
