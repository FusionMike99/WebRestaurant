using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class KitchenServiceTests(SqliteTestDb db)
{
    private async Task<(int OrderId, int DishId, string CookerId)> SeedOpenOrderWithAwaitingDishAsync()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        var place = new Place { Number = 7 };
        var waiter = new User { Id = "waiter-a", UserName = "waiterA", Name = "А", Surname = "Офіціант" };
        var cooker = new User { Id = "cook-1", UserName = "cook1", Name = "В", Surname = "Кухар" };
        db.Context.AddRange(category, unit, place, waiter, cooker);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Стейк", Weight = 300m, Cost = 345.50m, CategoryId = category.Id, DishUnitId = unit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        var order = new Order
        {
            CreateTime = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
            PlaceId = place.Id,
            UserId = waiter.Id,
            Amount = 691.00m,
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = dish.Id, Count = 2, UnitPrice = 345.50m, Status = DishPreparationStatus.Awaiting }]
        };
        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();

        return (order.Id, dish.Id, cooker.Id);
    }

    [Test]
    public async Task TransitionDishStatusAsync_RejectsInvalidSkipFromAwaitingToReady()
    {
        var (orderId, dishId, cookerId) = await SeedOpenOrderWithAwaitingDishAsync();
        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var result = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Ready, cookerId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task TransitionDishStatusAsync_AdvancesAwaitingToAcceptedToReadyAndClearsPendingQueue()
    {
        var (orderId, dishId, cookerId) = await SeedOpenOrderWithAwaitingDishAsync();
        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var accepted = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);
        var ready = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Ready, cookerId);
        var pending = await service.GetPendingDishesAsync(1, 20);

        using (Assert.Multiple())
        {
            await Assert.That(accepted.IsSuccess).IsTrue();
            await Assert.That(ready.IsSuccess).IsTrue();
            await Assert.That(pending.Items).IsEmpty();
        }
    }
}
