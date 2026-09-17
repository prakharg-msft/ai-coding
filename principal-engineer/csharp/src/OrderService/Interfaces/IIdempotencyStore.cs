using OrderService.Models;
using OrderService.Services;

namespace OrderService.Interfaces;

public interface IIdempotencyStore
{
    Task<IdempotencyExecutionResult> ExecuteAsync(
        string key,
        string requestFingerprint,
        Func<Task<ServiceResult<Order>>> operation);
}

public record IdempotencyExecutionResult(
    ServiceResult<Order> Result,
    bool IsReplay = false,
    bool IsConflict = false);
