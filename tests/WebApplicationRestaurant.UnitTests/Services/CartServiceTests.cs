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

        var first = service.AddOrIncrement("k", 10, 1m);
        var second = service.AddOrIncrement("k", 10, 2m);
        var items = service.GetItems("k");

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

        var result = service.AddOrIncrement("k", itemId, (decimal)step);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(service.GetItems("k")).IsEmpty();
        }
    }

    [Test]
    [Arguments(0d)]
    [Arguments(-2d)]
    public async Task UpdateQuantity_RejectsNonPositiveQuantity(double invalidQuantity)
    {
        var service = new CartService(new InMemoryCartStore());
        service.AddOrIncrement("k", 10, 3m);

        var result = service.UpdateQuantity("k", 10, (decimal)invalidQuantity);

        var item = await Assert.That(service.GetItems("k")).HasSingleItem();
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
        service.AddOrIncrement("k", 10, 1m);

        var result = service.UpdateQuantity("k", 999, 5m);

        var item = await Assert.That(service.GetItems("k")).HasSingleItem();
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
        service.AddOrIncrement("k", 10, 1m);

        var result = service.UpdateQuantity("k", 10, 5m);
        var items = service.GetItems("k");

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
        service.AddOrIncrement("k", 10, 1m);

        service.Remove("k", 10);

        await Assert.That(service.GetItems("k")).IsEmpty();
    }

    [Test]
    public async Task Clear_RemovesAllItemsFromCart()
    {
        var service = new CartService(new InMemoryCartStore());
        service.AddOrIncrement("k", 20, 1m);

        service.Clear("k");

        await Assert.That(service.GetItems("k")).IsEmpty();
    }
}
