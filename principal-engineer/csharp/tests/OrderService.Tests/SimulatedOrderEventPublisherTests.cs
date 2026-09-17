using OrderService.Simulated;
using Xunit;

namespace OrderService.Tests;

public class SimulatedOrderEventPublisherTests
{
    [Fact]
    public async Task Public_Method_Validates_Inputs()
    {
        var publisher = new SimulatedOrderEventPublisher(new SimulatedQueue());

        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishAsync("", "order"));
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishAsync("OrderPlaced", ""));
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishAsync(new string('x', 65), "order"));
        await Assert.ThrowsAsync<ArgumentException>(() => publisher.PublishAsync("OrderPlaced", new string('x', 129)));
    }
}
