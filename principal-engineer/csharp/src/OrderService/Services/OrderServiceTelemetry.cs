using System.Diagnostics;
using System.Diagnostics.Metrics;
using OrderService.Interfaces;

namespace OrderService.Services;

public sealed class OrderServiceTelemetry : IOrderServiceTelemetry
{
    private static readonly ActivitySource ActivitySource = new("OrderService");
    private static readonly Meter Meter = new("OrderService");
    private static readonly Counter<long> Attempts = Meter.CreateCounter<long>("orders.attempted");
    private static readonly Counter<long> Accepted = Meter.CreateCounter<long>("orders.accepted");
    private static readonly Counter<long> Rejected = Meter.CreateCounter<long>("orders.rejected");
    private static readonly Counter<long> Replays = Meter.CreateCounter<long>("orders.idempotency.replays");
    private static readonly Counter<long> IdempotencyConflicts = Meter.CreateCounter<long>("orders.idempotency.conflicts");
    private static readonly Counter<long> InventoryConflicts = Meter.CreateCounter<long>("orders.inventory.conflicts");
    private static readonly Counter<long> InventoryRetryCount = Meter.CreateCounter<long>("orders.inventory.retries");
    private static readonly Counter<long> EventsPublished = Meter.CreateCounter<long>("orders.events.published");
    private static readonly Counter<long> EventFailures = Meter.CreateCounter<long>("orders.events.failed");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("orders.duration", "ms");

    public IDisposable StartOrderAttempt(string? traceId)
    {
        if (traceId is { Length: > 64 })
        {
            throw new ArgumentException("Trace id cannot exceed 64 characters", nameof(traceId));
        }

        Attempts.Add(1);
        var activity = ActivitySource.StartActivity("PlaceOrder", ActivityKind.Internal);
        if (activity is not null && !string.IsNullOrWhiteSpace(traceId))
        {
            activity.SetTag("request.trace_id", traceId);
        }

        return activity is null ? NullScope.Instance : activity;
    }

    public void OrderAccepted(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        Accepted.Add(1);
        Duration.Record(elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("outcome", "accepted"));
    }

    public void OrderRejected(string reason, TimeSpan elapsed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        Rejected.Add(1, new KeyValuePair<string, object?>("reason", reason));
        Duration.Record(elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("outcome", "rejected"));
    }

    public void IdempotencyReplay() => Replays.Add(1);
    public void IdempotencyConflict() => IdempotencyConflicts.Add(1);
    public void InventoryConflict() => InventoryConflicts.Add(1);
    public void InventoryRetries(int retryCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);
        InventoryRetryCount.Add(retryCount);
    }

    public void EventPublished(string eventType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        EventsPublished.Add(1, new KeyValuePair<string, object?>("event.type", eventType));
    }

    public void EventPublicationFailed(string eventType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        EventFailures.Add(1, new KeyValuePair<string, object?>("event.type", eventType));
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();
        public void Dispose() { }
    }
}
