namespace OrderService.Interfaces;

public interface IOrderEventPublisher
{
    Task PublishAsync(string type, string orderId);
}
