"""Every item of a paged list: ``page`` from 1, ``page_size`` at most 100; answers ``{ items, page, pageSize, totalCount }``."""

from __future__ import annotations

from collections.abc import AsyncIterator, Awaitable, Callable
from typing import Any, TypeVar

MAX_PAGE_SIZE = 100

T = TypeVar("T")


async def all_pages(fetch_page: Callable[[int, int], Awaitable[Any]], page_size: int = MAX_PAGE_SIZE) -> AsyncIterator[Any]:
    """Fetches page after page until every item was returned.

    Example::

        async for incident in all_pages(lambda page, size: zelvo.v1.incidents.get(RequestConfiguration(
                query_parameters=IncidentsRequestBuilder.IncidentsRequestBuilderGetQueryParameters(page=page, page_size=size)))):
            ...
    """
    size = min(max(1, page_size), MAX_PAGE_SIZE)
    seen = 0
    page = 1
    while True:
        result = await fetch_page(page, size)
        if result is None:
            return
        items = (result.get("items") if isinstance(result, dict) else getattr(result, "items", None)) or []
        total = result.get("totalCount") if isinstance(result, dict) else getattr(result, "total_count", None)
        for item in items:
            yield item
        seen += len(items)
        if len(items) < size or (isinstance(total, int) and seen >= total):
            return
        page += 1
