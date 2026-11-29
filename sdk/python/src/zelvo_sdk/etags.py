"""ETags and If-Match, so another person's change is not overwritten (412 ``version-mismatch``)."""

from __future__ import annotations

import contextlib
import contextvars
from collections.abc import Iterator
from typing import Any, TypeVar

from kiota_abstractions.base_request_configuration import RequestConfiguration

_current: contextvars.ContextVar[ZelvoETag | None] = contextvars.ContextVar("zelvo_etag", default=None)

T = TypeVar("T")


class ZelvoETag:
    """Keeps the ETag of answers read inside :meth:`capture`.

    Example::

        etag = ZelvoETag()
        with etag.capture():
            incident = await zelvo.v1.incidents.by_id(id).get()
        await zelvo.v1.incidents.by_id(id).patch(change, if_match(etag))
    """

    def __init__(self) -> None:
        self.value: str | None = None

    @contextlib.contextmanager
    def capture(self) -> Iterator[ZelvoETag]:
        """Answers received in this block (this task) set :attr:`value`."""
        token = _current.set(self)
        try:
            yield self
        finally:
            _current.reset(token)


def record_etag(headers: Any) -> None:
    """Called by the transport with every successful answer's headers."""
    etag = _current.get()
    if etag is not None and headers.get("etag"):
        etag.value = headers.get("etag")


def if_match(etag: ZelvoETag | str | None, configuration: RequestConfiguration[Any] | None = None) -> RequestConfiguration[Any]:
    """Request configuration that sends ``If-Match`` with the ETag."""
    configuration = configuration or RequestConfiguration()
    value = etag.value if isinstance(etag, ZelvoETag) else etag
    if value:
        configuration.headers.add("If-Match", value)
    return configuration
