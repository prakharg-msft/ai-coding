from __future__ import annotations

import json
from dataclasses import dataclass
from datetime import datetime, timezone
from decimal import Decimal
from uuid import uuid4

from app.models import CreateOrderRequest, InventoryItem, Order
from app.simulated.cosmos import ConcurrencyError, SimulatedCosmosContainer
from app.simulated.queue import SimulatedQueue

_MAX_CAS_RETRIES = 5


@dataclass
class ServiceResult:
    status_code: int
    body: dict


class FulfillmentProcessor:
    """Outbox drainer: reliably publishes persisted events and advances the saga."""

    def __init__(self, orders: SimulatedCosmosContainer, outbox: SimulatedCosmosContainer, queue: SimulatedQueue):
        self.orders = orders
        self.outbox = outbox
        self.queue = queue

    def drain(self) -> int:
        # Consume unprocessed fulfillment work-items from the outbox. OrderPlaced /
        # OrderCancelled are already on the queue (published by the service at write
        # time); this loop advances the saga: fulfill placed orders and emit
        # OrderFulfilled. Safe to call repeatedly — the processed flag and the
        # status guard prevent re-fulfilling.
        pending = self.outbox.query(lambda e: not e.get("processed"))
        processed = 0
        for event in pending:
            if event["type"] == "OrderPlaced":
                order = self.orders.read_item(event["orderId"])
                if order is not None and order["status"] == "Placed":
                    order["status"] = "Fulfilled"
                    try:
                        self.orders.replace_item(order)
                    except ConcurrencyError:
                        continue  # leave unprocessed; a later drain retries
                    self.queue.send_message(json.dumps({"type": "OrderFulfilled", "orderId": order["id"]}))
            event["processed"] = True
            try:
                self.outbox.replace_item(event)
            except ConcurrencyError:
                pass
            processed += 1
        return processed


class OrderService:
    def __init__(self) -> None:
        self.orders = SimulatedCosmosContainer("orders")
        self.inventory = SimulatedCosmosContainer("inventory")
        self.idempotency = SimulatedCosmosContainer("idempotency")
        self.outbox = SimulatedCosmosContainer("outbox")
        self.queue = SimulatedQueue("order-events")
        self.fulfillment_processor = FulfillmentProcessor(self.orders, self.outbox, self.queue)
        self._seed_inventory()

    def _seed_inventory(self) -> None:
        for item in (
            InventoryItem(sku="SKU-1", available=10, reserved=0),
            InventoryItem(sku="SKU-2", available=5, reserved=0),
            InventoryItem(sku="SKU-3", available=0, reserved=0),
        ):
            self.inventory.create_item(item.model_dump())

    def create_order(self, request: CreateOrderRequest, idempotency_key: str | None) -> ServiceResult:
        if not request.lines:
            return ServiceResult(400, {"detail": "at least one order line is required"})
        if any(line.quantity <= 0 for line in request.lines):
            return ServiceResult(400, {"detail": "line quantity must be positive"})

        # Idempotency: claim the key atomically via a unique-id insert. A replay
        # either returns the finished order or is told the first is still in flight,
        # with no query-then-create race.
        if idempotency_key is not None:
            replay = self._claim_idempotency_key(idempotency_key)
            if replay is not None:
                return replay

        required: dict[str, int] = {}
        for line in request.lines:
            required[line.sku] = required.get(line.sku, 0) + line.quantity

        # Reserve each sku with a compare-and-set; compensate (release) if any sku
        # fails, so a partially-invalid multi-line order leaves inventory untouched
        # even under concurrent writers.
        reserved: dict[str, int] = {}
        for sku, quantity in required.items():
            failure = self._try_reserve(sku, quantity)
            if failure is not None:
                for done_sku, done_qty in reserved.items():
                    self._release(done_sku, done_qty)
                if idempotency_key is not None:
                    self.idempotency.delete_item(idempotency_key)
                return failure
            reserved[sku] = quantity

        total = sum((line.unitPrice * line.quantity for line in request.lines), Decimal(0))
        order = Order(
            id=str(uuid4()),
            idempotencyKey=idempotency_key,
            status="Placed",
            lines=request.lines,
            total=total,
            createdAt=datetime.now(timezone.utc).isoformat(),
        )
        stored_order = self.orders.create_item(order.model_dump(mode="json"))
        # Publish OrderPlaced to the queue for consumers, and record it in the outbox
        # as the fulfillment work-item the drainer acts on. The outbox gives drain a
        # durable, idempotent record of what still needs fulfilling.
        self.queue.send_message(json.dumps({"type": "OrderPlaced", "orderId": stored_order["id"]}))
        self._enqueue_event("OrderPlaced", stored_order["id"])
        if idempotency_key is not None:
            self._finalize_idempotency_key(idempotency_key, stored_order["id"])
        return ServiceResult(201, stored_order)

    def get_order(self, order_id: str) -> ServiceResult:
        order = self.orders.read_item(order_id)
        if order is None:
            return ServiceResult(404, {"detail": "order not found"})
        return ServiceResult(200, order)

    def cancel_order(self, order_id: str) -> ServiceResult:
        order = self.orders.read_item(order_id)
        if order is None:
            return ServiceResult(404, {"detail": "order not found"})
        if order["status"] == "Cancelled":
            return ServiceResult(200, order)
        if order["status"] != "Placed":
            # Fulfilled (or any non-Placed) orders can't be cancelled — their
            # reservations were already consumed, so restoring would corrupt counts.
            return ServiceResult(409, {"detail": f"cannot cancel order in status: {order['status']}"})

        # Transition the order first (conditional write); only then compensate
        # inventory, so a stale-etag conflict aborts before touching stock.
        order["status"] = "Cancelled"
        try:
            stored_order = self.orders.replace_item(order)
        except ConcurrencyError:
            return ServiceResult(409, {"detail": "order was modified concurrently, please retry"})

        restore: dict[str, int] = {}
        for line in order["lines"]:
            restore[line["sku"]] = restore.get(line["sku"], 0) + line["quantity"]
        for sku, quantity in restore.items():
            self._release(sku, quantity)

        self.queue.send_message(json.dumps({"type": "OrderCancelled", "orderId": order_id}))
        return ServiceResult(200, stored_order)

    def get_inventory(self, sku: str) -> ServiceResult:
        item = self.inventory.read_item(sku)
        if item is None:
            return ServiceResult(404, {"detail": "inventory item not found"})
        return ServiceResult(200, item)

    def drain_events(self) -> ServiceResult:
        return ServiceResult(200, {"processed": self.fulfillment_processor.drain()})

    # --- internal helpers -------------------------------------------------

    def _try_reserve(self, sku: str, quantity: int) -> ServiceResult | None:
        """Reserve stock atomically. Returns None on success, else a ServiceResult."""
        for _ in range(_MAX_CAS_RETRIES):
            item = self.inventory.read_item(sku)
            if item is None:
                return ServiceResult(409, {"detail": f"unknown sku: {sku}"})
            if item["available"] < quantity:
                return ServiceResult(409, {"detail": f"insufficient inventory for sku: {sku}"})
            item["available"] -= quantity
            item["reserved"] += quantity
            try:
                self.inventory.replace_item(item)
                return None
            except ConcurrencyError:
                continue
        return ServiceResult(503, {"detail": f"inventory contention for sku: {sku}, please retry"})

    def _release(self, sku: str, quantity: int) -> None:
        """Compensating action: return previously reserved stock."""
        for _ in range(_MAX_CAS_RETRIES):
            item = self.inventory.read_item(sku)
            if item is None:
                return
            item["available"] += quantity
            item["reserved"] = max(0, item["reserved"] - quantity)
            try:
                self.inventory.replace_item(item)
                return
            except ConcurrencyError:
                continue

    def _claim_idempotency_key(self, key: str) -> ServiceResult | None:
        """Atomically claim a key. Returns a replay ServiceResult, or None to proceed."""
        try:
            self.idempotency.create_item({"id": key, "orderId": None})
            return None
        except ValueError:
            record = self.idempotency.read_item(key)
            if record and record.get("orderId"):
                order = self.orders.read_item(record["orderId"])
                if order is not None:
                    return ServiceResult(200, order)
            return ServiceResult(409, {"detail": "duplicate request already in progress"})

    def _finalize_idempotency_key(self, key: str, order_id: str) -> None:
        record = self.idempotency.read_item(key)
        if record is not None:
            record["orderId"] = order_id
            self.idempotency.replace_item(record)

    def _enqueue_event(self, event_type: str, order_id: str) -> None:
        self.outbox.create_item(
            {"id": str(uuid4()), "type": event_type, "orderId": order_id, "processed": False}
        )
