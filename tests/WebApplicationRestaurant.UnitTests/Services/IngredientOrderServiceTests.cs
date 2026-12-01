using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class IngredientOrderServiceTests(SqliteTestDb db)
{
    private sealed record ProcurementFixture(
        Ingredient Ingredient,
        User Cooker,
        CartService CartService,
        IngredientOrderService Service);

    private async Task<ProcurementFixture> CreateFixtureAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        var cartService = new CartService(new InMemoryCartStore());
        var service = new IngredientOrderService(db.Context, cartService, clock, NullLogger<IngredientOrderService>.Instance);

        var unit = new IngredientUnit { Name = "кілограм" };
        var cooker = new User { Id = "cook-1", UserName = "cook1", Name = "Максим", Surname = "Кухар" };
        db.Context.AddRange(unit, cooker);
        await db.Context.SaveChangesAsync();

        var ingredient = new Ingredient
        {
            Name = "Картопля",
            Count = 10.0m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = unit.Id
        };
        db.Context.Ingredients.Add(ingredient);
        await db.Context.SaveChangesAsync();

        return new ProcurementFixture(ingredient, cooker, cartService, service);
    }

    private static async Task<int> CreatePotatoOrderAsync(ProcurementFixture fixture)
    {
        var added = await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);
        var updated = fixture.Service.UpdateCartItemQuantity(fixture.Ingredient.Id, 4.5m);
        await Assert.That(added.IsSuccess).IsTrue();
        await Assert.That(updated.IsSuccess).IsTrue();

        var created = await fixture.Service.CreateOrderAsync(new DateOnly(2026, 12, 1), fixture.Cooker.Id);
        await Assert.That(created.IsSuccess).IsTrue();
        return created.Value;
    }

    [Test]
    public async Task CreateOrderAsync_RejectsEmptyCart()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.Service.CreateOrderAsync(new DateOnly(2026, 12, 1), fixture.Cooker.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreateOrderAsync_CreatesOrderAndClearsCart()
    {
        var fixture = await CreateFixtureAsync();

        var orderId = await CreatePotatoOrderAsync(fixture);

        using (Assert.Multiple())
        {
            await Assert.That(orderId).IsGreaterThan(0);
            await Assert.That(fixture.CartService.GetItems(CartService.IngredientOrderCartKey)).IsEmpty();
        }
    }

    [Test]
    public async Task CloseOrderAndReplenishStockAsync_ReplenishesStockAndUpdatesDeliveryDate()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreatePotatoOrderAsync(fixture);

        var closed = await fixture.Service.CloseOrderAndReplenishStockAsync(orderId);
        var replenished = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == fixture.Ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(closed.IsSuccess).IsTrue();
            await Assert.That(replenished.Count).IsEqualTo(14.5m);
            await Assert.That(replenished.DeliveryDate).IsEqualTo(new DateOnly(2026, 11, 30));
        }
    }

    [Test]
    public async Task CloseOrderAndReplenishStockAsync_RejectsDoubleCloseWithoutDoubleReplenishment()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreatePotatoOrderAsync(fixture);
        var firstClose = await fixture.Service.CloseOrderAndReplenishStockAsync(orderId);
        await Assert.That(firstClose.IsSuccess).IsTrue();

        var secondClose = await fixture.Service.CloseOrderAndReplenishStockAsync(orderId);
        var afterSecond = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == fixture.Ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(secondClose.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(afterSecond.Count).IsEqualTo(14.5m);
        }
    }
}
