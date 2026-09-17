using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OrderService.Interfaces;
using OrderService.Models;
using OrderService.Simulated;

namespace OrderService.Services;

public partial class OrderService
{
    private const int MaxIdLength = 128;
    private const int MaxIdempotencyKeyLength = 128;
    private const int MaxSkuLength = 64;
    private readonly SimulatedCosmosContainer<Order> _orders;
    private readonly IInventoryRepository _inventory;
    private readonly IIdempotencyStore _idempotencyStore;
    private readonly IOrderEventPublisher _eventPublisher;
    private readonly IOrderServiceTelemetry _telemetry;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        SimulatedCosmosContainer<Order> orders,
        IInventoryRepository inventory,
        IIdempotencyStore idempotencyStore,
        IOrderEventPublisher eventPublisher,
        IOrderServiceTelemetry telemetry,
        ILogger<OrderService> logger)
    {
        _orders = orders ?? throw new ArgumentNullException(nameof(orders));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _idempotencyStore = idempotencyStore ?? throw new ArgumentNullException(nameof(idempotencyStore));
        _eventPublisher = eventPublisher ?? throw new ArgumentNullException(nameof(eventPublisher));
        _telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ServiceResult<Order>> PlaceOrderAsync(string? idempotencyKey, CreateOrderRequest? request)
    {
        var stopwatch = Stopwatch.StartNew();
        using var activity = SafeTelemetry(
            () => _telemetry.StartOrderAttempt(Activity.Current?.TraceId.ToString()),
            NullScope.Instance);
        using var logScope = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["TraceId"] = Activity.Current?.TraceId.ToString()
        });

        var validation = ValidateAndNormalizeRequest(request);
        if (validation.Error is not null)
        {
            _logger.LogWarning("Order rejected during validation: {Reason}", validation.Error);
            SafeTelemetry(() => _telemetry.OrderRejected("validation", stopwatch.Elapsed));
            return ServiceResult<Order>.BadRequest(validation.Error);
        }

        var normalizedKey = NormalizeIdempotencyKey(idempotencyKey, out var keyError);
        if (keyError is not null)
        {
            _logger.LogWarning("Order rejected due to invalid idempotency key");
            SafeTelemetry(() => _telemetry.OrderRejected("invalid_idempotency_key", stopwatch.Elapsed));
            return ServiceResult<Order>.BadRequest(keyError);
        }

        var normalized = validation.Request!;
        if (normalizedKey is null)
        {
            return await CreateOrderAsync(normalized, null, stopwatch);
        }

        var requestFingerprint = FingerprintRequest(normalized);
        using var idempotencyScope = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["IdempotencyFingerprint"] = FingerprintDiagnosticValue(normalizedKey)
        });

        var execution = await _idempotencyStore.ExecuteAsync(
            normalizedKey,
            requestFingerprint,
            () => CreateOrderAsync(normalized, normalizedKey, stopwatch));

        if (execution.IsConflict)
        {
            _logger.LogWarning("Idempotency conflict rejected");
            SafeTelemetry(_telemetry.IdempotencyConflict);
            SafeTelemetry(() => _telemetry.OrderRejected("idempotency_conflict", stopwatch.Elapsed));
        }
        else if (execution.IsReplay)
        {
            _logger.LogInformation("Idempotent order replay returned order {OrderId}", execution.Result.Value?.Id);
            SafeTelemetry(_telemetry.IdempotencyReplay);
        }

        return execution.Result;
    }

    public async Task<ServiceResult<Order>> GetOrderAsync(string id)
    {
        if (!TryValidateId(id, out var error))
        {
            return ServiceResult<Order>.BadRequest(error!);
        }

        var order = await _orders.ReadItemAsync(id);
        return order is null
            ? ServiceResult<Order>.NotFound($"Order '{id}' not found")
            : ServiceResult<Order>.Ok(order);
    }

    public async Task<ServiceResult<Order>> CancelOrderAsync(string id)
    {
        if (!TryValidateId(id, out var error))
        {
            return ServiceResult<Order>.BadRequest(error!);
        }

        var order = await _orders.ReadItemAsync(id);
        if (order is null)
        {
            return ServiceResult<Order>.NotFound($"Order '{id}' not found");
        }

        if (order.Status == "Cancelled")
        {
            return ServiceResult<Order>.Ok(order);
        }

        order.Status = "Cancelled";
        await _orders.ReplaceItemAsync(order);
        await PublishAsync("OrderCancelled", order.Id);
        return ServiceResult<Order>.Ok(order);
    }

    public async Task<ServiceResult<InventoryView>> GetInventoryAsync(string sku)
    {
        var normalizedSku = NormalizeSku(sku, out var error);
        if (error is not null)
        {
            return ServiceResult<InventoryView>.BadRequest(error);
        }

        var item = await _inventory.GetAsync(normalizedSku!);
        return item is null
            ? ServiceResult<InventoryView>.NotFound($"SKU '{normalizedSku}' not found")
            : ServiceResult<InventoryView>.Ok(new InventoryView(item.Sku, item.Available, item.Reserved));
    }

    public Task<ServiceResult<int>> DrainAndFulfillAsync()
    {
        throw new NotImplementedException("Bonus: implement the OrderPlaced -> Fulfilled saga.");
    }

    private async Task<ServiceResult<Order>> CreateOrderAsync(
        NormalizedOrderRequest request,
        string? idempotencyKey,
        Stopwatch stopwatch)
    {
        var quantities = request.Lines
            .GroupBy(line => line.Sku, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity), StringComparer.Ordinal);
        var reservationResult = await _inventory.ReserveAsync(quantities);
        SafeTelemetry(() => _telemetry.InventoryRetries(reservationResult.RetryCount));
        if (reservationResult.RetryCount > 0)
        {
            _logger.LogInformation(
                "Inventory reservation completed after {RetryCount} optimistic concurrency retries",
                reservationResult.RetryCount);
        }

        if (!reservationResult.Succeeded)
        {
            _logger.LogWarning(
                "Inventory reservation rejected after {RetryCount} retries: {Reason}",
                reservationResult.RetryCount,
                reservationResult.Error);
            SafeTelemetry(_telemetry.InventoryConflict);
            SafeTelemetry(() => _telemetry.OrderRejected("inventory_conflict", stopwatch.Elapsed));
            return ServiceResult<Order>.Conflict(reservationResult.Error ?? "Inventory reservation failed");
        }

        var reservation = reservationResult.Reservation!;
        var order = new Order
        {
            Id = Guid.NewGuid().ToString("D"),
            IdempotencyKey = idempotencyKey,
            Status = "Placed",
            Lines = request.Lines.Select(line => new OrderLine
            {
                Sku = line.Sku,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice
            }).ToList(),
            Total = request.Lines.Sum(line => line.UnitPrice),
            CreatedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
        };

        var completed = false;
        var orderCreated = false;
        try
        {
            await _orders.CreateItemAsync(order);
            orderCreated = true;
            await PublishAsync("OrderPlaced", order.Id);
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                if (orderCreated)
                {
                    await _orders.DeleteItemAsync(order.Id);
                }

                await _inventory.ReleaseAsync(reservation);
                _logger.LogWarning("Rolled back incomplete order creation for order {OrderId}", order.Id);
            }
        }

        _logger.LogInformation(
            "Order {OrderId} accepted with {LineCount} normalized lines",
            order.Id,
            order.Lines.Count);
        SafeTelemetry(() => _telemetry.OrderAccepted(stopwatch.Elapsed));
        return ServiceResult<Order>.Created(order);
    }

    private async Task PublishAsync(string type, string orderId)
    {
        var published = false;
        try
        {
            await _eventPublisher.PublishAsync(type, orderId);
            published = true;
            SafeTelemetry(() => _telemetry.EventPublished(type));
            _logger.LogInformation("Published event {EventType} for order {OrderId}", type, orderId);
        }
        finally
        {
            if (!published)
            {
                SafeTelemetry(() => _telemetry.EventPublicationFailed(type));
                _logger.LogError("Failed to publish event {EventType} for order {OrderId}", type, orderId);
            }
        }
    }

    private static (NormalizedOrderRequest? Request, string? Error) ValidateAndNormalizeRequest(CreateOrderRequest? request)
    {
        if (request is null)
        {
            return (null, "Request is required");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            return (null, "Order must contain at least one line");
        }

        if (request.Lines.Count > 100)
        {
            return (null, "Order cannot contain more than 100 lines");
        }

        var lines = new List<OrderLine>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            if (line is null)
            {
                return (null, "Order lines cannot contain null values");
            }

            var sku = NormalizeSku(line.Sku, out var skuError);
            if (skuError is not null)
            {
                return (null, skuError);
            }

            if (line.Quantity is <= 0 or > 1_000_000)
            {
                return (null, "Line quantity must be between 1 and 1,000,000");
            }

            if (line.UnitPrice is <= 0 or > 1_000_000)
            {
                return (null, "Line unit price must be between 0 and 1,000,000");
            }

            lines.Add(new OrderLine { Sku = sku!, Quantity = line.Quantity, UnitPrice = line.UnitPrice });
        }

        var normalizedLines = lines
            .GroupBy(line => (line.Sku, line.UnitPrice))
            .Select(group => new OrderLine
            {
                Sku = group.Key.Sku,
                UnitPrice = group.Key.UnitPrice,
                Quantity = checked(group.Sum(line => line.Quantity))
            })
            .OrderBy(line => line.Sku, StringComparer.Ordinal)
            .ThenBy(line => line.UnitPrice)
            .ToList();

        return (new NormalizedOrderRequest(normalizedLines), null);
    }

    private static string? NormalizeIdempotencyKey(string? key, out string? error)
    {
        error = null;
        if (key is null)
        {
            return null;
        }

        var normalized = key.Trim();
        if (normalized.Length == 0)
        {
            error = "Idempotency-Key cannot be empty";
            return null;
        }

        if (normalized.Length > MaxIdempotencyKeyLength || !IdempotencyKeyPattern().IsMatch(normalized))
        {
            error = "Idempotency-Key must be 1-128 ASCII letters, digits, '.', '_', ':', or '-'";
            return null;
        }

        return normalized;
    }

    private static string? NormalizeSku(string? sku, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(sku))
        {
            error = "SKU is required";
            return null;
        }

        var normalized = sku.Trim().ToUpperInvariant();
        if (normalized.Length > MaxSkuLength || !SkuPattern().IsMatch(normalized))
        {
            error = "SKU must be 1-64 ASCII letters, digits, '.', '_', or '-'";
            return null;
        }

        return normalized;
    }

    private static bool TryValidateId(string? id, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(id))
        {
            error = "Order id is required";
            return false;
        }

        if (id.Length > MaxIdLength || !IdPattern().IsMatch(id))
        {
            error = "Order id contains invalid characters or exceeds 128 characters";
            return false;
        }

        return true;
    }

    private static string FingerprintRequest(NormalizedOrderRequest request)
    {
        var canonical = string.Join(
            "\n",
            request.Lines.Select(line =>
                $"{line.Sku}|{line.Quantity}|{line.UnitPrice.ToString(CultureInfo.InvariantCulture)}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static string FingerprintDiagnosticValue(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12];

    private void SafeTelemetry(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Order telemetry operation failed");
        }
    }

    private T SafeTelemetry<T>(Func<T> action, T fallback)
    {
        try
        {
            return action();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Order telemetry operation failed");
            return fallback;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._:-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IdempotencyKeyPattern();

    [GeneratedRegex("^[A-Z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SkuPattern();

    [GeneratedRegex("^[A-Za-z0-9._:-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    private sealed record NormalizedOrderRequest(IReadOnlyList<OrderLine> Lines);

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();
        public void Dispose() { }
    }
}
