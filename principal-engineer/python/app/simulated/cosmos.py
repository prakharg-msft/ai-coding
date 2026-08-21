from __future__ import annotations

from copy import deepcopy
from typing import Any, Callable
from uuid import uuid4


class ConcurrencyError(Exception):
    """Raised when a conditional replace fails because the item changed since it was read."""


class SimulatedCosmosContainer:
    def __init__(self, name: str):
        self.name = name
        self._items: dict[str, dict[str, Any]] = {}

    def _key(self, item: dict[str, Any]) -> str:
        item_id = item.get("id") or item.get("sku")
        if not item_id:
            raise ValueError("item must contain 'id' or 'sku'")
        return item_id

    def create_item(self, item: dict[str, Any]) -> dict[str, Any]:
        item_id = self._key(item)
        if item_id in self._items:
            raise ValueError(f"item already exists: {item_id}")
        stored = deepcopy(item)
        stored["_etag"] = uuid4().hex
        self._items[item_id] = stored
        return deepcopy(stored)

    def read_item(self, id: str) -> dict[str, Any] | None:
        item = self._items.get(id)
        return deepcopy(item) if item is not None else None

    def query(self, predicate: Callable[[dict[str, Any]], bool]) -> list[dict[str, Any]]:
        return [deepcopy(item) for item in self._items.values() if predicate(deepcopy(item))]

    def replace_item(self, item: dict[str, Any]) -> dict[str, Any]:
        item_id = self._key(item)
        current = self._items.get(item_id)
        if current is None:
            raise KeyError(item_id)
        # Conditional write: the caller must present the _etag it read. This models
        # Cosmos' If-Match / optimistic concurrency and turns a lost update into a
        # detectable ConcurrencyError.
        if item.get("_etag") != current["_etag"]:
            raise ConcurrencyError(item_id)
        stored = deepcopy(item)
        stored["_etag"] = uuid4().hex
        self._items[item_id] = stored
        return deepcopy(stored)

    def delete_item(self, id: str) -> None:
        self._items.pop(id, None)
