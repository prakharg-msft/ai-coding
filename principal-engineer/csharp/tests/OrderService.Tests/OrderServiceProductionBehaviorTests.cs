using Microsoft.Extensions.Logging.Abstractions;
using OrderService.Interfaces;
using OrderService.Models;
using OrderService.Services;
using OrderService.Simulated;
using Xunit;

namespace OrderService.Tests;

public class OrderServiceProductionBehaviorTests
{
    [Fact]
    public async Task Telemetry_Failures_Do_Not_Change_Accepted_Outcome()
    {
        var inventory = new InMemoryInventoryRepository();
        var queue = new SimulatedQueue();
        var service = CreateService(
            inventory,
            new SimulatedOrderEventPublisher(queue),
            new ThrowingTelemetry());

        var result = await service.PlaceOrderAsync(
            "telemetry-key",
            new CreateOrderRequest([new OrderLine { Sku = "SKU-1", Quantity = 1, UnitPrice = 10m }]));

        Assert.Equal(201, result.Status);
        Assert.Equal(1, queue.Count);
        var item = await inventory.GetAsync("SKU-1");
        Assert.Equal(9, item!.Available);
    }

    [Fact]
    public async Task Publication_Failure_Rolls_Back_And_Allows_Key_Retry()
    {
        var inventory = new InMemoryInventoryRepository();
        var queue = new SimulatedQueue();
        var publisher = new FailOncePublisher(new SimulatedOrderEventPublisher(queue));
        var service = CreateService(inventory, publisher, new OrderServiceTelemetry());
        var request = new CreateOrderRequest(
            [new OrderLine { Sku = "SKU-1", Quantity = 2, UnitPrice = 10m }]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PlaceOrderAsync("retry-key", request));
        var afterFailure = await inventory.GetAsync("SKU-1");
        Assert.Equal(10, afterFailure!.Available);
        Assert.Equal(0, afterFailure.Reserved);

        var retry = await service.PlaceOrderAsync("retry-key", request);

        Assert.Equal(201, retry.Status);
        Assert.Equal(1, queue.Count);
        var afterRetry = await inventory.GetAsync("SKU-1");
        Assert.Equal(8, afterRetry!.Available);
        Assert.Equal(2, afterRetry.Reserved);
    }

    [Fact]
    public async Task Public_Service_Methods_Reject_Invalid_Inputs()
    {
        var service = CreateService(
            new InMemoryInventoryRepository(),
            new SimulatedOrderEventPublisher(new SimulatedQueue()),
            new OrderServiceTelemetry());

        Assert.Equal(400, (await service.PlaceOrderAsync(null, null)).Status);
        Assert.Equal(
            400,
            (await service.PlaceOrderAsync(null, new CreateOrderRequest([null!]))).Status);
        Assert.Equal(
            400,
            (await service.PlaceOrderAsync(
                " ",
                new CreateOrderRequest([new OrderLine { Sku = "SKU-1", Quantity = 1, UnitPrice = 1m }]))).Status);
        Assert.Equal(400, (await service.GetOrderAsync(" ")).Status);
        Assert.Equal(400, (await service.CancelOrderAsync(new string('x', 129))).Status);
        Assert.Equal(400, (await service.GetInventoryAsync("bad sku")).Status);
    }

    private static Services.OrderService CreateService(
        IInventoryRepository inventory,
        IOrderEventPublisher publisher,
        IOrderServiceTelemetry telemetry) =>
        new(
            new SimulatedCosmosContainer<Order>(),
            inventory,
            new InMemoryIdempotencyStore(),
            publisher,
            telemetry,
            NullLogger<Services.OrderService>.Instance);

    private sealed class FailOncePublisher(IOrderEventPublisher inner) : IOrderEventPublisher
    {
        private int _attempts;

        public Task PublishAsync(string type, string orderId)
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new InvalidOperationException("Transient publication failure");
            }

            return inner.PublishAsync(type, orderId);
        }
    }

    private sealed class ThrowingTelemetry : IOrderServiceTelemetry
    {
        public IDisposable StartOrderAttempt(string? traceId) => throw new InvalidOperationException();
        public void OrderAccepted(TimeSpan elapsed) => throw new InvalidOperationException();
        public void OrderRejected(string reason, TimeSpan elapsed) => throw new InvalidOperationException();
        public void IdempotencyReplay() => throw new InvalidOperationException();
        public void IdempotencyConflict() => throw new InvalidOperationException();
        public void InventoryConflict() => throw new InvalidOperationException();
        public void InventoryRetries(int retryCount) => throw new InvalidOperationException();
        public void EventPublished(string eventType) => throw new InvalidOperationException();
        public void EventPublicationFailed(string eventType) => throw new InvalidOperationException();
    }
}
