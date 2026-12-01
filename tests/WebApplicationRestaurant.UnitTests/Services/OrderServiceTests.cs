using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class OrderServiceTests(SqliteTestDb db)
{
    private sealed record OrderFixture(
        Place Place,
        Dish Dish,
        User WaiterA,
        User WaiterB,
        User Cooker,
        FakeTimeProvider Clock,
        CartService CartService,
        OrderService OrderService,
        KitchenService KitchenService);

    private async Task<OrderFixture> CreateFixtureAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var cartService = new CartService(new InMemoryCartStore());
        var orderService = new OrderService(db.Context, cartService, clock, NullLogger<OrderService>.Instance);
        var kitchenService = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        var place = new Place { Number = 7 };
        var waiterA = new User { Id = "waiter-a", UserName = "waiterA", Name = "А", Surname = "Офіціант" };
        var waiterB = new User { Id = "waiter-b", UserName = "waiterB", Name = "Б", Surname = "Офіціант" };
        var cooker = new User { Id = "cook-1", UserName = "cook1", Name = "В", Surname = "Кухар" };
        db.Context.AddRange(category, unit, place, waiterA, waiterB, cooker);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Стейк", Weight = 300m, Cost = 345.50m, CategoryId = category.Id, DishUnitId = unit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        return new OrderFixture(place, dish, waiterA, waiterB, cooker, clock, cartService, orderService, kitchenService);
    }

    private static async Task<int> CreateTwoSteaksOrderAsync(OrderFixture fixture)
    {
        var added = await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        var updated = fixture.OrderService.UpdateCartItemQuantity(fixture.Dish.Id, 2);
        await Assert.That(added.IsSuccess).IsTrue();
        await Assert.That(updated.IsSuccess).IsTrue();

        var created = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);
        await Assert.That(created.IsSuccess).IsTrue();
        return created.Value;
    }

    [Test]
    public async Task CreateOrderAsync_RejectsEmptyCart()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreateOrderAsync_CalculatesServerSideAmountAndClearsCart()
    {
        var fixture = await CreateFixtureAsync();

        var orderId = await CreateTwoSteaksOrderAsync(fixture);
        var details = await fixture.OrderService.GetOrderDetailsForWaiterAsync(orderId, fixture.WaiterA.Id);

        await Assert.That(details.IsSuccess).IsTrue();
        await Assert.That(details.Value).IsNotNull();
        var line = await Assert.That(details.Value!.Items).HasSingleItem();

        using (Assert.Multiple())
        {
            await Assert.That(fixture.CartService.GetItems(CartService.CustomerOrderCartKey)).IsEmpty();
            await Assert.That(details.Value.Amount).IsEqualTo(691.00m);
            await Assert.That(line.UnitPrice).IsEqualTo(345.50m);
            await Assert.That(line.LineTotal).IsEqualTo(691.00m);
        }
    }

    [Test]
    public async Task WaiterOwnership_DeniesViewingAndClosingAnotherWaitersOrder()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreateTwoSteaksOrderAsync(fixture);

        var forbiddenDetails = await fixture.OrderService.GetOrderDetailsForWaiterAsync(orderId, fixture.WaiterB.Id);
        var forbiddenClose = await fixture.OrderService.CloseOrderForWaiterAsync(orderId, fixture.WaiterB.Id);

        using (Assert.Multiple())
        {
            await Assert.That(forbiddenDetails.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(forbiddenClose.Status).IsEqualTo(ResultStatus.Forbidden);
        }
    }

    [Test]
    public async Task CloseOrderForWaiterAsync_RejectsClosingWhileDishesAreNotReady()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreateTwoSteaksOrderAsync(fixture);

        var unreadyClose = await fixture.OrderService.CloseOrderForWaiterAsync(orderId, fixture.WaiterA.Id);

        await Assert.That(unreadyClose.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CloseOrderForWaiterAsync_ClosesOrderAndRecordsFinishTimeAndCookerWhenAllDishesReady()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreateTwoSteaksOrderAsync(fixture);

        var accepted = await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Accepted, fixture.Cooker.Id);
        var ready = await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Ready, fixture.Cooker.Id);
        await Assert.That(accepted.IsSuccess).IsTrue();
        await Assert.That(ready.IsSuccess).IsTrue();

        fixture.Clock.Advance(TimeSpan.FromMinutes(25));
        var closeOk = await fixture.OrderService.CloseOrderForWaiterAsync(orderId, fixture.WaiterA.Id);
        var closedDetails = await fixture.OrderService.GetOrderDetailsForWaiterAsync(orderId, fixture.WaiterA.Id);

        await Assert.That(closeOk.IsSuccess).IsTrue();
        await Assert.That(closedDetails.Value).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(closedDetails.Value!.Status).IsEqualTo(CustomerOrderStatus.Closed);
            await Assert.That(closedDetails.Value.FinishTime).IsEqualTo(fixture.Clock.GetUtcNow());
            await Assert.That(closedDetails.Value.Items[0].CookerFullName).IsEqualTo("В Кухар");
        }
    }
}
