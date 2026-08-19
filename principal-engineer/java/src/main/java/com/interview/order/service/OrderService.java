package com.interview.order.service;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.interview.order.model.CreateOrderRequest;
import com.interview.order.model.InventoryItem;
import com.interview.order.model.InventoryView;
import com.interview.order.model.Order;
import com.interview.order.simulated.SimulatedCosmosContainer;
import com.interview.order.simulated.SimulatedQueue;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.stereotype.Service;

import java.time.OffsetDateTime;
import java.util.Objects;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Order processing logic over the simulated Cosmos containers (orders,
 * inventory) and the simulated Queue (order-events).
 *
 * NOTE FOR CANDIDATE: this class contains several correctness defects around
 * idempotency, inventory reservation, cancellation/compensation and order
 * totals. The test suite specifies the intended behaviour. Use your AI agent
 * to find and fix them, then design and implement the bonus fulfillment saga.
 */
@Service
public class OrderService {
    private final SimulatedCosmosContainer<Order> orders;
    private final SimulatedCosmosContainer<InventoryItem> inventory;
    private final SimulatedQueue queue;
    private final ObjectMapper objectMapper;
    private final ConcurrentHashMap<String, Object> orderLocks = new ConcurrentHashMap<>();

    public OrderService(
            @Qualifier("ordersContainer") SimulatedCosmosContainer<Order> orders,
            @Qualifier("inventoryContainer") SimulatedCosmosContainer<InventoryItem> inventory,
            SimulatedQueue queue,
            ObjectMapper objectMapper) {
        this.orders = orders;
        this.inventory = inventory;
        this.queue = queue;
        this.objectMapper = objectMapper;
        seed();
    }

    private void seed() {
        inventory.createItem(new InventoryItem("SKU-1", 10, 0));
        inventory.createItem(new InventoryItem("SKU-2", 5, 0));
        inventory.createItem(new InventoryItem("SKU-3", 0, 0));
    }

    public ServiceResult<Order> placeOrder(String idempotencyKey, CreateOrderRequest request) {
        if (request.getLines() == null || request.getLines().isEmpty()) {
            return ServiceResult.badRequest("Order must contain at least one line");
        }
        if (request.getLines().stream().anyMatch(line -> line.getQuantity() <= 0)) {
            return ServiceResult.badRequest("Line quantity must be positive");
        }

        // FIX #1: Idempotency — if we already have an order with this key, return it.
        if (idempotencyKey != null) {
            var existing = orders.query(o -> idempotencyKey.equals(o.getIdempotencyKey()));
            if (!existing.isEmpty()) {
                return ServiceResult.created(existing.get(0));
            }
        }

        // FIX #2: Inventory validation and reservation.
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

        Order order = new Order();
        order.setId(UUID.randomUUID().toString());
        order.setIdempotencyKey(idempotencyKey);
        order.setStatus("Placed");
        order.setLines(request.getLines());
        // FIX #4: total uses quantity * unitPrice.
        order.setTotal(request.getLines().stream()
                .mapToDouble(line -> line.getQuantity() * line.getUnitPrice()).sum());
        order.setCreatedAt(OffsetDateTime.now().toString());

        orders.createItem(order);
        publish("OrderPlaced", order.getId());
        return ServiceResult.created(order);
    }

    public ServiceResult<Order> getOrder(String id) {
        Order order = orders.readItem(id);
        return order == null
                ? ServiceResult.notFound("Order '" + id + "' not found")
                : ServiceResult.ok(order);
    }

    public ServiceResult<Order> cancelOrder(String id) {
        Object lock = orderLocks.computeIfAbsent(id, k -> new Object());
        synchronized (lock) {
            Order order = orders.readItem(id);
            if (order == null) {
                return ServiceResult.notFound("Order '" + id + "' not found");
            }

            if (Objects.equals(order.getStatus(), "Cancelled")) {
                return ServiceResult.ok(order);
            }

            // FIX #3: Release reserved stock back to available before marking cancelled.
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
            return ServiceResult.ok(order);
        }
    }

    public ServiceResult<InventoryView> getInventory(String sku) {
        InventoryItem item = inventory.readItem(sku);
        return item == null
                ? ServiceResult.notFound("SKU '" + sku + "' not found")
                : ServiceResult.ok(new InventoryView(item.getSku(), item.getAvailable(), item.getReserved()));
    }

    /**
     * BONUS — event-driven fulfillment saga. Now handled by FulfillmentService.
     */

    private void publish(String type, String orderId) {
        try {
            queue.sendMessage(objectMapper.writeValueAsString(new Event(type, orderId)));
        } catch (JsonProcessingException e) {
            throw new IllegalStateException("Unable to publish event", e);
        }
    }

    private record Event(String type, String orderId) {
    }
}
