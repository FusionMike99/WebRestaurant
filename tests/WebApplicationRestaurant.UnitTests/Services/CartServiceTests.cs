using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

public sealed class CartServiceTests
{
    [Test]
    public async Task AddOrIncrement_AccumulatesQuantityForSameItem()
    {
        var service = new CartService(new InMemoryCartStore());

        var first = await service.AddOrIncrementAsync("k", 10, 1m);
        var second = await service.AddOrIncrementAsync("k", 10, 2m);
        var items = await service.GetItemsAsync("k");

        var item = await Assert.That(items).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(second.IsSuccess).IsTrue();
            await Assert.That(item.Quantity).IsEqualTo(3m);
        }
    }

    [Test]
    [Arguments(0, 1d)]
    [Arguments(-1, 1d)]
    [Arguments(10, 0d)]
    [Arguments(10, -0.5d)]
    public async Task AddOrIncrement_RejectsNonPositiveItemIdOrStep(int itemId, double step)
    {
        var service = new CartService(new InMemoryCartStore());

        var result = await service.AddOrIncrementAsync("k", itemId, (decimal)step);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(await service.GetItemsAsync("k")).IsEmpty();
        }
    }

    [Test]
    [Arguments(0d)]
    [Arguments(-2d)]
    public async Task UpdateQuantity_RejectsNonPositiveQuantity(double invalidQuantity)
    {
        var service = new CartService(new InMemoryCartStore());
        await service.AddOrIncrementAsync("k", 10, 3m);

        var result = await service.UpdateQuantityAsync("k", 10, (decimal)invalidQuantity);

        var item = await Assert.That(await service.GetItemsAsync("k")).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(item.Quantity).IsEqualTo(3m);
        }
    }

    [Test]
    public async Task UpdateQuantity_ReturnsNotFoundWhenItemNotInCart()
    {
        var service = new CartService(new InMemoryCartStore());
        await service.AddOrIncrementAsync("k", 10, 1m);

        var result = await service.UpdateQuantityAsync("k", 999, 5m);

        var item = await Assert.That(await service.GetItemsAsync("k")).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(item.ItemId).IsEqualTo(10);
            await Assert.That(item.Quantity).IsEqualTo(1m);
        }
    }

    [Test]
    public async Task UpdateQuantity_UpdatesExistingItemQuantity()
    {
        var service = new CartService(new InMemoryCartStore());
        await service.AddOrIncrementAsync("k", 10, 1m);

        var result = await service.UpdateQuantityAsync("k", 10, 5m);
        var items = await service.GetItemsAsync("k");

        var item = await Assert.That(items).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(item.Quantity).IsEqualTo(5m);
        }
    }

    [Test]
    public async Task Remove_DeletesItemFromCart()
    {
        var service = new CartService(new InMemoryCartStore());
        await service.AddOrIncrementAsync("k", 10, 1m);

        await service.RemoveAsync("k", 10);

        await Assert.That(await service.GetItemsAsync("k")).IsEmpty();
    }

    [Test]
    public async Task Clear_RemovesAllItemsFromCart()
    {
        var service = new CartService(new InMemoryCartStore());
        await service.AddOrIncrementAsync("k", 20, 1m);

        await service.ClearAsync("k");

        await Assert.That(await service.GetItemsAsync("k")).IsEmpty();
    }

    [Test]
    public async Task AddOrIncrement_And_UpdateQuantity_RejectExceedingMaxQuantity()
    {
        var service = new CartService(new InMemoryCartStore());
        await service.AddOrIncrementAsync("k", 10, 9m, maxQuantity: 10m);

        var incrementOverflow = await service.AddOrIncrementAsync("k", 10, 2m, maxQuantity: 10m);
        var updateOverflow = await service.UpdateQuantityAsync("k", 10, 11m, maxQuantity: 10m);
        var items = await service.GetItemsAsync("k");

        var item = await Assert.That(items).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(incrementOverflow.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(updateOverflow.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(item.Quantity).IsEqualTo(9m);
        }
    }
}
