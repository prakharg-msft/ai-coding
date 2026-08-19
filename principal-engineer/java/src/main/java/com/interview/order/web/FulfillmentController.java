package com.interview.order.web;

import com.interview.order.service.FulfillmentService;
import com.interview.order.service.ServiceResult;
import com.interview.order.simulated.SimulatedQueue;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;

import java.util.Map;

@RestController
@RequestMapping("/internal")
public class FulfillmentController {
    private final FulfillmentService fulfillmentService;
    private final SimulatedQueue queue;

    public FulfillmentController(FulfillmentService fulfillmentService, SimulatedQueue queue) {
        this.fulfillmentService = fulfillmentService;
        this.queue = queue;
    }

    @PostMapping("/drain-events")
    public ResponseEntity<?> drainEvents() {
        ServiceResult<Integer> result = fulfillmentService.drainAndFulfill();
        return ResponseEntity.ok(Map.of("processed", result.getValue()));
    }

    @GetMapping("/events")
    public ResponseEntity<?> events() {
        return ResponseEntity.ok(queue.messages());
    }
}
