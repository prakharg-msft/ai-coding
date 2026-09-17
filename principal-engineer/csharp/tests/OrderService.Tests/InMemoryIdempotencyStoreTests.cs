using OrderService.Models;
using OrderService.Services;
using OrderService.Simulated;
using Xunit;

namespace OrderService.Tests;

public class InMemoryIdempotencyStoreTests
{
    private const string Fingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public async Task Concurrent_Callers_Execute_Operation_Once()
    {
        var store = new InMemoryIdempotencyStore();
        var executions = 0;
        var order = new Order { Id = "order-1" };

        async Task<ServiceResult<Order>> Operation()
        {
            Interlocked.Increment(ref executions);
            await Task.Delay(25);
            return ServiceResult<Order>.Created(order);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => store.ExecuteAsync("key", Fingerprint, Operation)));

        Assert.Equal(1, executions);
        Assert.All(results, result => Assert.Same(order, result.Result.Value));
        Assert.Equal(19, results.Count(result => result.IsReplay));
    }

    [Fact]
    public async Task Failed_Operation_Does_Not_Poison_Key()
    {
        var store = new InMemoryIdempotencyStore();
        var executions = 0;

        Task<ServiceResult<Order>> Operation()
        {
            executions++;
            return Task.FromResult(
                executions == 1
                    ? ServiceResult<Order>.Conflict("transient")
                    : ServiceResult<Order>.Created(new Order { Id = "order-2" }));
        }

        var first = await store.ExecuteAsync("key", Fingerprint, Operation);
        var second = await store.ExecuteAsync("key", Fingerprint, Operation);

        Assert.Equal(409, first.Result.Status);
        Assert.Equal(201, second.Result.Status);
        Assert.Equal(2, executions);
    }

    [Fact]
    public async Task Different_Fingerprint_Does_Not_Invoke_Second_Operation()
    {
        var store = new InMemoryIdempotencyStore();
        var executions = 0;
        await store.ExecuteAsync("key", Fingerprint, () =>
        {
            executions++;
            return Task.FromResult(ServiceResult<Order>.Created(new Order { Id = "order-1" }));
        });

        var result = await store.ExecuteAsync(
            "key",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            () =>
        {
            executions++;
            return Task.FromResult(ServiceResult<Order>.Created(new Order { Id = "order-2" }));
        });

        Assert.True(result.IsConflict);
        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task Public_Method_Guards_Inputs()
    {
        var store = new InMemoryIdempotencyStore();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ExecuteAsync("", new string('a', 64), () => Task.FromResult(ServiceResult<Order>.Created(new Order()))));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ExecuteAsync("key", "", () => Task.FromResult(ServiceResult<Order>.Created(new Order()))));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.ExecuteAsync("key", new string('a', 64), null!));
    }
}
