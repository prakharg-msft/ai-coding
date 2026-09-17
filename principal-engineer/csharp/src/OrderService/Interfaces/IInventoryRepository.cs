using OrderService.Models;

namespace OrderService.Interfaces;

public interface IInventoryRepository
{
    Task<InventoryItem?> GetAsync(string sku);
    Task<InventoryReservationResult> ReserveAsync(IReadOnlyDictionary<string, int> quantities);
    Task ReleaseAsync(InventoryReservation reservation);
}

public record InventoryReservation(IReadOnlyDictionary<string, int> Quantities);

public record InventoryReservationResult(
    bool Succeeded,
    InventoryReservation? Reservation = null,
    string? Error = null,
    int RetryCount = 0);
