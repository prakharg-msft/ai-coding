# Order Processing Service — Bug Fix & Implementation Notes

## Project Context

The Order Processing Service is a Spring Boot Java application that places customer orders, reserves inventory, and emits domain events. It uses simulated (in-memory) Azure Cosmos DB and Azure Storage Queue.

Inventory seeded on startup:
- SKU-1: available=10, reserved=0
- SKU-2: available=5, reserved=0
- SKU-3: available=0, reserved=0

The test suite had 9 failing tests covering 4 intentional bugs + 2 unimplemented bonus features.

---

## Setup

- **JDK:** OpenJDK 26 (installed via Homebrew alongside Maven)
- **Maven:** 3.9.16
- **Run tests:** `export JAVA_HOME=/opt/homebrew/opt/openjdk/libexec/openjdk.jdk/Contents/Home && mvn test`
- **Run app:** `mvn spring-boot:run`

---

## Bug Fixes

### BUG #1 — Idempotency Ignored

**Test:** `repeatedIdempotencyKeyReturnsSameOrderAndReservesOnce`
Posts the same order twice with `Idempotency-Key: "key-1"` and asserts both responses return the same order ID, and inventory is only reserved once (available=8, reserved=2).

**Before** (no check — every request creates a new order):
```java
// BUG #1: the Idempotency-Key is ignored — a repeated request creates a
// brand new order instead of returning the previously created one.

Order order = new Order();
order.setId(UUID.randomUUID().toString());
// ...always creates new
```

**After:**
```java
if (idempotencyKey != null) {
    var existing = orders.query(o -> idempotencyKey.equals(o.getIdempotencyKey()));
    if (!existing.isEmpty()) {
        return ServiceResult.created(existing.get(0));
    }
}
```

---

### BUG #2 — No Inventory Reservation

**Tests:**
- `validOrderReservesInventory` — places order for 3 of SKU-1, asserts available=7, reserved=3
- `oversellIsRejectedAndInventoryUnchanged` — orders 99 of SKU-1 (only 10 available), expects 409 Conflict
- `unknownSkuIsRejected` — orders non-existent "SKU-X", expects 409 Conflict

**Before** (no validation, no stock update):
```java
// BUG #2: inventory is neither checked nor updated here. Insufficient
// stock (oversell) and unknown SKUs are accepted, and Available/Reserved
// counts are never changed.

Order order = new Order();
// ...order created regardless of stock
```

**After** (two-pass: validate then reserve):
```java
// First pass — validate all lines (SKU exists + sufficient stock).
for (var line : request.getLines()) {
    InventoryItem item = inventory.readItem(line.getSku());
    if (item == null) {
        return ServiceResult.conflict("Unknown SKU: " + line.getSku());
    }
    if (item.getAvailable() < line.getQuantity()) {
        return ServiceResult.conflict("Insufficient stock for SKU: " + line.getSku());
    }
}
// Second pass — reserve stock (decrement available, increment reserved).
for (var line : request.getLines()) {
    InventoryItem item = inventory.readItem(line.getSku());
    item.setAvailable(item.getAvailable() - line.getQuantity());
    item.setReserved(item.getReserved() + line.getQuantity());
    inventory.replaceItem(item);
}
```

---

### BUG #3 — Cancel Didn't Release Stock

**Tests:**
- `cancelRestoresInventory` — places order for 4 of SKU-1 (available drops to 6), cancels, asserts available=10, reserved=0
- `cancelTwiceDoesNotDoubleRestore` — cancels same order twice, asserts inventory is still exactly 10 (not 14)

**Before** (just flips status, inventory untouched):
```java
// BUG #3: the order is marked cancelled but the reserved inventory is
// never released back to Available.
order.setStatus("Cancelled");
orders.replaceItem(order);
publish("OrderCancelled", order.getId());
```

**After** (release stock, then flip status):
```java
for (var line : order.getLines()) {
    InventoryItem item = inventory.readItem(line.getSku());
    if (item != null) {
        item.setAvailable(item.getAvailable() + line.getQuantity());
        item.setReserved(item.getReserved() - line.getQuantity());
        inventory.replaceItem(item);
    }
}
order.setStatus("Cancelled");
orders.replaceItem(order);
publish("OrderCancelled", order.getId());
```

**Idempotent cancel:** The existing early-return `if (status == "Cancelled") return ok(order)` ensures the second cancel call short-circuits without touching inventory.

---

### BUG #4 — Order Total Ignored Quantity

**Test:** `orderTotalUsesQuantity` — places order with (SKU-1, qty=2, price=10.0) and (SKU-2, qty=3, price=5.0), asserts total=35.0.

**Before:**
```java
order.setTotal(request.getLines().stream().mapToDouble(line -> line.getUnitPrice()).sum());
// Result: 10.0 + 5.0 = 15.0
```

**After:**
```java
order.setTotal(request.getLines().stream()
        .mapToDouble(line -> line.getQuantity() * line.getUnitPrice()).sum());
// Result: (2*10.0) + (3*5.0) = 35.0
```

---

## Concurrency Fix — Cancel Race Condition

**Problem:** Two concurrent cancel calls on the same order could both pass the `status != "Cancelled"` guard before either updates the status, causing double stock restoration.

**Solution:** Per-order synchronized lock using a `ConcurrentHashMap<String, Object>`:

```java
private final ConcurrentHashMap<String, Object> orderLocks = new ConcurrentHashMap<>();

public ServiceResult<Order> cancelOrder(String id) {
    Object lock = orderLocks.computeIfAbsent(id, k -> new Object());
    synchronized (lock) {
        // read order, check status, release stock, update status
    }
}
```

- Same order ID: threads serialize on the same lock object, preventing double-restore
- Different order IDs: threads use independent lock objects, run fully in parallel

**Tests added:**
- `concurrentCancelSameOrderDoesNotDoubleRestore` — 10 parallel cancel calls on same order, asserts inventory restored exactly once
- `concurrentCancelDifferentOrdersRunsInParallel` — 2 orders cancelled in parallel, both succeed independently

---

## Bonus — Fulfillment Saga

**New component: `FulfillmentService`** — queue consumer separated from OrderService.

Flow:
1. `queue.receive()` drains pending messages since last call
2. Filters for `OrderPlaced` events
3. Loads each order, checks it's still in `"Placed"` state (skips if already fulfilled/cancelled)
4. Transitions status to `"Fulfilled"`
5. Publishes `OrderFulfilled` event to the queue
6. Returns count of orders fulfilled

**New component: `FulfillmentController`** — serves internal endpoints:
- `POST /internal/drain-events` — delegates to `FulfillmentService.drainAndFulfill()`
- `GET /internal/events` — returns all queue messages for observability

**Design decision:** Separated fulfillment from order placement to maintain clean boundaries. OrderService handles command-side operations (place, cancel). FulfillmentService handles saga-side operations (async event processing). They share the same Cosmos containers and queue but have distinct responsibilities.

---

## Final Test Results

```
Tests run: 14, Failures: 0, Errors: 0, Skipped: 0
BUILD SUCCESS
```

All 12 original tests + 2 new concurrency tests pass.

---

## Files Modified

- `java/src/main/java/com/interview/order/service/OrderService.java` — Fixed all 4 bugs + added per-order locking
- `java/src/main/java/com/interview/order/web/OrderController.java` — Removed drain-events/events endpoints (moved)
- `java/src/test/java/com/interview/order/OrderApiTests.java` — Added 2 concurrency tests

## Files Created

- `java/src/main/java/com/interview/order/service/FulfillmentService.java` — Bonus fulfillment saga consumer
- `java/src/main/java/com/interview/order/web/FulfillmentController.java` — Internal drain-events controller
