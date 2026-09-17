using System.Collections.Concurrent;
using OrderService.Interfaces;
using OrderService.Models;
using OrderService.Services;

namespace OrderService.Simulated;

public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public async Task<IdempotencyExecutionResult> ExecuteAsync(
        string key,
        string requestFingerprint,
        Func<Task<ServiceResult<Order>>> operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestFingerprint);
        ArgumentNullException.ThrowIfNull(operation);
        if (key.Length > 128)
        {
            throw new ArgumentException("Idempotency key cannot exceed 128 characters", nameof(key));
        }

        if (requestFingerprint.Length != 64 || requestFingerprint.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new ArgumentException("Request fingerprint must be a SHA-256 hexadecimal value", nameof(requestFingerprint));
        }

        var candidate = new Entry(
            requestFingerprint,
            () => ExecuteAndRemoveOnFailureAsync(key, operation));
        var entry = _entries.GetOrAdd(key, candidate);
        if (!StringComparer.Ordinal.Equals(entry.RequestFingerprint, requestFingerprint))
        {
            return new IdempotencyExecutionResult(
                ServiceResult<Order>.Conflict("Idempotency key was already used for a different request"),
                IsConflict: true);
        }

        return new IdempotencyExecutionResult(
            await entry.Operation.Value,
            IsReplay: !ReferenceEquals(candidate, entry));
    }

    private async Task<ServiceResult<Order>> ExecuteAndRemoveOnFailureAsync(
        string key,
        Func<Task<ServiceResult<Order>>> operation)
    {
        var succeeded = false;
        try
        {
            var result = await operation();
            succeeded = result.Status is >= 200 and < 300;
            return result;
        }
        finally
        {
            if (!succeeded && _entries.TryGetValue(key, out var entry))
            {
                _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
            }
        }
    }

    private sealed class Entry(
        string requestFingerprint,
        Func<Task<ServiceResult<Order>>> operation)
    {
        public string RequestFingerprint { get; } = requestFingerprint;
        public Lazy<Task<ServiceResult<Order>>> Operation { get; } =
            new(operation, LazyThreadSafetyMode.ExecutionAndPublication);
    }
}
