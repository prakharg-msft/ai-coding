using System.Diagnostics;
using OrderService.Services;
using Xunit;

namespace OrderService.Tests;

public class OrderServiceTelemetryTests
{
    [Fact]
    public void All_Production_Telemetry_Operations_Are_Safe_To_Record()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "OrderService",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(listener);
        var telemetry = new OrderServiceTelemetry();

        using (telemetry.StartOrderAttempt("0123456789abcdef0123456789abcdef"))
        {
            telemetry.OrderAccepted(TimeSpan.FromMilliseconds(10));
            telemetry.OrderRejected("validation", TimeSpan.FromMilliseconds(5));
            telemetry.IdempotencyReplay();
            telemetry.IdempotencyConflict();
            telemetry.InventoryConflict();
            telemetry.InventoryRetries(2);
            telemetry.EventPublished("OrderPlaced");
            telemetry.EventPublicationFailed("OrderPlaced");
        }

        using var noTraceAttempt = telemetry.StartOrderAttempt(null);
    }

    [Fact]
    public void Public_Methods_Reject_Invalid_Dimensions()
    {
        var telemetry = new OrderServiceTelemetry();

        Assert.Throws<ArgumentException>(() => telemetry.StartOrderAttempt(new string('a', 65)));
        Assert.Throws<ArgumentOutOfRangeException>(() => telemetry.OrderAccepted(TimeSpan.FromMilliseconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => telemetry.OrderRejected("validation", TimeSpan.FromMilliseconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => telemetry.InventoryRetries(-1));
        Assert.Throws<ArgumentException>(() => telemetry.EventPublished(""));
        Assert.Throws<ArgumentException>(() => telemetry.EventPublicationFailed(""));
    }
}
