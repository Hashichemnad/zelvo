"""Problem details (RFC 9457) as a typed error."""

from __future__ import annotations

import json
from typing import Any

import httpx


class ZelvoApiError(Exception):
    """A request the API refused: the HTTP status, Zelvo's stable ``code`` (for example
    ``validation-failed``, ``version-mismatch``, ``rate-limited``), the title and the errors per field."""

    def __init__(self, status: int, code: str | None, title: str | None, detail: str | None, errors: dict[str, list[str]], body: str | None) -> None:
        super().__init__(f"{status} {code or 'error'}: {title or detail or 'The request was refused.'}")
        self.status = status
        self.code = code
        self.title = title
        self.detail = detail
        self.errors = errors
        self.body = body

    @property
    def version_mismatch(self) -> bool:
        """412: the record changed since its ETag was read."""
        return self.status == 412

    @classmethod
    def from_response(cls, response: httpx.Response, text: str) -> ZelvoApiError:
        """The error of a refused answer whose body is ``text``."""
        text = text[: 64 * 1024]
        code = title = detail = None
        errors: dict[str, list[str]] = {}
        try:
            body: Any = json.loads(text)
        except ValueError:
            body = None
        if isinstance(body, dict):
            code = _str(body.get("code")) or _str(body.get("error"))
            title = _str(body.get("title")) or _str(body.get("error_description"))
            detail = _str(body.get("detail"))
            if isinstance(body.get("errors"), dict):
                for field, value in body["errors"].items():
                    errors[field] = [str(v) for v in value] if isinstance(value, list) else [str(value)]
        return cls(response.status_code, code, title, detail, errors, text or None)


def _str(value: Any) -> str | None:
    return value if isinstance(value, str) else None
