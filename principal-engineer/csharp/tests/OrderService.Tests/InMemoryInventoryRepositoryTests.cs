using OrderService.Interfaces;
using OrderService.Simulated;
using Xunit;

namespace OrderService.Tests;

public class InMemoryInventoryRepositoryTests
{
    [Fact]
    public async Task Concurrent_Reservations_Do_Not_Oversell()
    {
        var repository = new InMemoryInventoryRepository();
        var requests = Enumerable.Range(0, 20)
            .Select(_ => repository.ReserveAsync(new Dictionary<string, int> { ["SKU-1"] = 1 }));

        var results = await Task.WhenAll(requests);
        Assert.Equal(10, results.Count(result => result.Succeeded));
        Assert.Equal(10, results.Count(result => !result.Succeeded));

        var inventory = await repository.GetAsync("SKU-1");
        Assert.Equal(0, inventory!.Available);
        Assert.Equal(10, inventory.Reserved);
    }

    [Fact]
    public async Task MultiSku_Reservation_Is_All_Or_Nothing()
    {
        var repository = new InMemoryInventoryRepository();
        var result = await repository.ReserveAsync(new Dictionary<string, int>
        {
            ["SKU-1"] = 3,
            ["SKU-3"] = 1
        });

        Assert.False(result.Succeeded);
        var inventory = await repository.GetAsync("SKU-1");
        Assert.Equal(10, inventory!.Available);
        Assert.Equal(0, inventory.Reserved);
    }

    [Fact]
    public async Task Release_Restores_A_Completed_Reservation()
    {
        var repository = new InMemoryInventoryRepository();
        var result = await repository.ReserveAsync(new Dictionary<string, int> { ["SKU-2"] = 3 });

        await repository.ReleaseAsync(result.Reservation!);

        var inventory = await repository.GetAsync("SKU-2");
        Assert.Equal(5, inventory!.Available);
        Assert.Equal(0, inventory.Reserved);
        Assert.Equal(2, inventory.Version);
    }

    [Fact]
    public async Task Public_Methods_Guard_Inputs()
    {
        IInventoryRepository repository = new InMemoryInventoryRepository();
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetAsync(""));
        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.ReserveAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.ReserveAsync(new Dictionary<string, int>()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            repository.ReserveAsync(new Dictionary<string, int> { ["SKU-1"] = 0 }));
        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.ReleaseAsync(null!));
    }

    [Fact]
    public async Task Unknown_Sku_Returns_Conflict_Without_Mutation()
    {
        var repository = new InMemoryInventoryRepository();
        var result = await repository.ReserveAsync(new Dictionary<string, int> { ["SKU-X"] = 1 });

        Assert.False(result.Succeeded);
        Assert.Contains("not found", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(10, (await repository.GetAsync("SKU-1"))!.Available);
    }

    [Fact]
    public async Task Reservation_Cannot_Be_Released_Twice()
    {
        var repository = new InMemoryInventoryRepository();
        var result = await repository.ReserveAsync(new Dictionary<string, int> { ["SKU-2"] = 5 });
        await repository.ReleaseAsync(result.Reservation!);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.ReleaseAsync(result.Reservation!));
        Assert.Equal(5, (await repository.GetAsync("SKU-2"))!.Available);
    }
}
