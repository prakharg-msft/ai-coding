namespace OrderService.Interfaces;

public interface IOrderServiceTelemetry
{
    IDisposable StartOrderAttempt(string? traceId);
    void OrderAccepted(TimeSpan elapsed);
    void OrderRejected(string reason, TimeSpan elapsed);
    void IdempotencyReplay();
    void IdempotencyConflict();
    void InventoryConflict();
    void InventoryRetries(int retryCount);
    void EventPublished(string eventType);
    void EventPublicationFailed(string eventType);
}
