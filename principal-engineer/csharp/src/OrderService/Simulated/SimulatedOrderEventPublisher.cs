using System.Text.Json;
using OrderService.Interfaces;

namespace OrderService.Simulated;

public sealed class SimulatedOrderEventPublisher(SimulatedQueue queue) : IOrderEventPublisher
{
    public Task PublishAsync(string type, string orderId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(orderId);
        if (type.Length > 64)
        {
            throw new ArgumentException("Event type cannot exceed 64 characters", nameof(type));
        }

        if (orderId.Length > 128)
        {
            throw new ArgumentException("Order id cannot exceed 128 characters", nameof(orderId));
        }

        return queue.SendMessageAsync(JsonSerializer.Serialize(new { type, orderId }));
    }
}
