using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using OrderService.Interfaces;
using OrderService.Models;

namespace OrderService.Simulated;

public sealed partial class InMemoryInventoryRepository : IInventoryRepository
{
    private const int MaxRetries = 5;
    private readonly ConcurrentDictionary<string, InventoryItem> _items = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.Ordinal);

    public InMemoryInventoryRepository()
    {
        Seed("SKU-1", 10);
        Seed("SKU-2", 5);
        Seed("SKU-3", 0);
    }

    public Task<InventoryItem?> GetAsync(string sku)
    {
        ValidateSku(sku);
        return Task.FromResult(_items.TryGetValue(sku, out var item) ? Clone(item) : null);
    }

    public Task<InventoryReservationResult> ReserveAsync(IReadOnlyDictionary<string, int> quantities)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        if (quantities.Count == 0)
        {
            throw new ArgumentException("At least one inventory quantity is required", nameof(quantities));
        }

        foreach (var (sku, quantity) in quantities)
        {
            ValidateSku(sku);
            if (quantity is <= 0 or > 1_000_000)
            {
                throw new ArgumentOutOfRangeException(nameof(quantities), "Quantity must be between 1 and 1,000,000");
            }
        }

        var orderedSkus = quantities.Keys.Order(StringComparer.Ordinal).ToArray();
        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            var snapshots = new Dictionary<string, InventoryItem>(StringComparer.Ordinal);
            foreach (var sku in orderedSkus)
            {
                if (!_items.TryGetValue(sku, out var item))
                {
                    return Task.FromResult(new InventoryReservationResult(false, Error: $"SKU '{sku}' not found", RetryCount: attempt));
                }

                snapshots[sku] = Clone(item);
                if (item.Available < quantities[sku])
                {
                    return Task.FromResult(new InventoryReservationResult(false, Error: $"Insufficient inventory for SKU '{sku}'", RetryCount: attempt));
                }
            }

            var acquired = new List<object>(orderedSkus.Length);
            try
            {
                foreach (var sku in orderedSkus)
                {
                    var gate = _gates.GetOrAdd(sku, static _ => new object());
                    Monitor.Enter(gate);
                    acquired.Add(gate);
                }

                if (orderedSkus.Any(sku => !_items.TryGetValue(sku, out var current) || current.Version != snapshots[sku].Version))
                {
                    continue;
                }

                foreach (var sku in orderedSkus)
                {
                    var current = _items[sku];
                    var quantity = quantities[sku];
                    _items[sku] = new InventoryItem
                    {
                        Sku = sku,
                        Available = current.Available - quantity,
                        Reserved = current.Reserved + quantity,
                        Version = current.Version + 1
                    };
                }

                return Task.FromResult(new InventoryReservationResult(
                    true,
                    new InventoryReservation(new Dictionary<string, int>(quantities, StringComparer.Ordinal)),
                    RetryCount: attempt));
            }
            finally
            {
                for (var index = acquired.Count - 1; index >= 0; index--)
                {
                    Monitor.Exit(acquired[index]);
                }
            }
        }

        return Task.FromResult(new InventoryReservationResult(false, Error: "Inventory changed concurrently; retry the order", RetryCount: MaxRetries));
    }

    public Task ReleaseAsync(InventoryReservation reservation)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        if (reservation.Quantities.Count == 0)
        {
            throw new ArgumentException("Reservation must contain at least one quantity", nameof(reservation));
        }

        foreach (var (sku, quantity) in reservation.Quantities)
        {
            ValidateSku(sku);
            if (quantity is <= 0 or > 1_000_000)
            {
                throw new ArgumentOutOfRangeException(nameof(reservation), "Quantity must be between 1 and 1,000,000");
            }
        }

        var orderedSkus = reservation.Quantities.Keys.Order(StringComparer.Ordinal).ToArray();
        var acquired = new List<object>(orderedSkus.Length);
        try
        {
            foreach (var sku in orderedSkus)
            {
                var gate = _gates.GetOrAdd(sku, static _ => new object());
                Monitor.Enter(gate);
                acquired.Add(gate);
            }

            foreach (var sku in orderedSkus)
            {
                if (!_items.TryGetValue(sku, out var item) || item.Reserved < reservation.Quantities[sku])
                {
                    throw new InvalidOperationException($"Reservation for SKU '{sku}' cannot be released");
                }
            }

            foreach (var sku in orderedSkus)
            {
                var quantity = reservation.Quantities[sku];
                var current = _items[sku];
                _items[sku] = new InventoryItem
                {
                    Sku = sku,
                    Available = current.Available + quantity,
                    Reserved = current.Reserved - quantity,
                    Version = current.Version + 1
                };
            }

            return Task.CompletedTask;
        }
        finally
        {
            for (var index = acquired.Count - 1; index >= 0; index--)
            {
                Monitor.Exit(acquired[index]);
            }
        }
    }

    private void Seed(string sku, int available)
    {
        _items[sku] = new InventoryItem { Sku = sku, Available = available };
        _gates[sku] = new object();
    }

    private static InventoryItem Clone(InventoryItem item) => new()
    {
        Sku = item.Sku,
        Available = item.Available,
        Reserved = item.Reserved,
        Version = item.Version
    };

    private static void ValidateSku(string sku)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        if (sku.Length > 64 || !SkuPattern().IsMatch(sku))
        {
            throw new ArgumentException("SKU must be 1-64 uppercase ASCII letters, digits, '.', '_', or '-'", nameof(sku));
        }
    }

    [GeneratedRegex("^[A-Z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SkuPattern();
}
