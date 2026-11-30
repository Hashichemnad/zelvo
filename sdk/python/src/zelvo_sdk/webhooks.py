"""Checks Zelvo's outgoing webhooks (Standard Webhooks, standardwebhooks.com)."""

from __future__ import annotations

import base64
import binascii
import hashlib
import hmac
import time


def verify_webhook(secret: str, webhook_id: str | None, timestamp: str | None, signature: str | None, body: str | bytes,
                   tolerance_seconds: int = 300, now: float | None = None) -> bool:
    """Whether the delivery is from Zelvo.

    The headers ``webhook-id``, ``webhook-timestamp`` and ``webhook-signature`` (``v1,`` + base64 of
    HMAC-SHA256 over ``{id}.{timestamp}.{body}`` keyed with the bytes of the ``whsec_`` secret;
    several separated by spaces during a rotation), within five minutes. Pass the raw body.
    """
    if not webhook_id or not timestamp or not signature or not timestamp.isdigit() or not secret.startswith("whsec_"):
        return False
    if abs((now if now is not None else time.time()) - int(timestamp)) > tolerance_seconds:
        return False
    try:
        key = base64.b64decode(secret[6:], validate=True)
    except (binascii.Error, ValueError):
        return False
    payload = body if isinstance(body, bytes) else body.encode("utf-8")
    expected = hmac.new(key, webhook_id.encode() + b"." + timestamp.encode() + b"." + payload, hashlib.sha256).digest()
    for candidate in signature.split(" "):
        if not candidate.startswith("v1,"):
            continue
        try:
            given = base64.b64decode(candidate[3:], validate=True)
        except (binascii.Error, ValueError):
            continue
        if hmac.compare_digest(given, expected):
            return True
    return False
