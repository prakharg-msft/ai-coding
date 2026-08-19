package com.interview.order.service;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.interview.order.model.Order;
import com.interview.order.simulated.SimulatedCosmosContainer;
import com.interview.order.simulated.SimulatedQueue;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.stereotype.Service;

import java.util.List;
import java.util.Objects;

/**
 * Queue consumer that drains OrderPlaced events and transitions orders to Fulfilled.
 * Separated from OrderService to maintain a clean boundary between command (placing/cancelling)
 * and saga (async fulfillment) concerns.
 */
@Service
public class FulfillmentService {
    private final SimulatedCosmosContainer<Order> orders;
    private final SimulatedQueue queue;
    private final ObjectMapper objectMapper;

    public FulfillmentService(
            @Qualifier("ordersContainer") SimulatedCosmosContainer<Order> orders,
            SimulatedQueue queue,
            ObjectMapper objectMapper) {
        this.orders = orders;
        this.queue = queue;
        this.objectMapper = objectMapper;
    }

    /**
     * Drains pending OrderPlaced events from the queue, transitions each order
     * to "Fulfilled" (if still in "Placed" state), and publishes an OrderFulfilled event.
     *
     * Idempotent: already-fulfilled or cancelled orders are skipped.
     *
     * @return the number of orders successfully fulfilled in this batch.
     */
    public ServiceResult<Integer> drainAndFulfill() {
        List<String> messages = queue.receive();
        int fulfilled = 0;

        for (String message : messages) {
            try {
                JsonNode event = objectMapper.readTree(message);
                String type = event.get("type").asText();
                if (!"OrderPlaced".equals(type)) {
                    continue;
                }

                String orderId = event.get("orderId").asText();
                Order order = orders.readItem(orderId);
                if (order == null) {
                    continue;
                }

                // Only fulfill orders that are still in "Placed" state (idempotent)
                if (!Objects.equals(order.getStatus(), "Placed")) {
                    continue;
                }

                order.setStatus("Fulfilled");
                orders.replaceItem(order);
                publish("OrderFulfilled", orderId);
                fulfilled++;
            } catch (JsonProcessingException e) {
                // Skip malformed messages
            }
        }

        return ServiceResult.ok(fulfilled);
    }

    private void publish(String type, String orderId) {
        try {
            String json = objectMapper.writeValueAsString(new Event(type, orderId));
            queue.sendMessage(json);
        } catch (JsonProcessingException e) {
            throw new IllegalStateException("Unable to publish event", e);
        }
    }

    private record Event(String type, String orderId) {
    }
}
