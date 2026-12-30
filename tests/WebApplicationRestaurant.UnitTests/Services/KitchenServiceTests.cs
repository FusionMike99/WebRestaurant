using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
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
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = dish.Id, Count = 2, UnitPrice = 345.50m, Status = DishPreparationStatus.Awaiting }]
        };
        order.RecalculateAmount();
        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();

        return (order.Id, dish.Id, cooker.Id);
    }

    [Test]
    public async Task GetPendingDishesAsync_ReturnsOnlyAwaitingAndAcceptedFromOpenOrdersOrderedAndPaginated()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        var place1 = new Place { Number = 1 };
        var place2 = new Place { Number = 2 };
        var waiter = new User { Id = "w-1", UserName = "w1", Name = "Олег", Surname = "Офіціант" };
        var cooker = new User { Id = "c-1", UserName = "c1", Name = "Іван", Surname = "Кухар" };
        db.Context.AddRange(category, unit, place1, place2, waiter, cooker);
        await db.Context.SaveChangesAsync();

        var dishA = new Dish { Name = "Борщ", Weight = 350m, Cost = 120m, CategoryId = category.Id, DishUnitId = unit.Id };
        var dishB = new Dish { Name = "Стейк", Weight = 300m, Cost = 340m, CategoryId = category.Id, DishUnitId = unit.Id };
        var dishReady = new Dish { Name = "Салат", Weight = 200m, Cost = 90m, CategoryId = category.Id, DishUnitId = unit.Id };
        db.Context.AddRange(dishA, dishB, dishReady);
        await db.Context.SaveChangesAsync();

        var earlierOrder = new Order
        {
            CreateTime = new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.Zero),
            PlaceId = place1.Id,
            UserId = waiter.Id,
            Status = CustomerOrderStatus.Open,
            Items =
            [
                new OrderItem { DishId = dishB.Id, Count = 1, UnitPrice = 340m, Status = DishPreparationStatus.Accepted, CookerUserId = cooker.Id },
                new OrderItem { DishId = dishA.Id, Count = 2, UnitPrice = 120m, Status = DishPreparationStatus.Awaiting },
                new OrderItem { DishId = dishReady.Id, Count = 1, UnitPrice = 90m, Status = DishPreparationStatus.Ready, CookerUserId = cooker.Id }
            ]
        };
        earlierOrder.RecalculateAmount();
        var laterOrder = new Order
        {
            CreateTime = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
            PlaceId = place2.Id,
            UserId = waiter.Id,
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = dishA.Id, Count = 1, UnitPrice = 120m, Status = DishPreparationStatus.Awaiting }]
        };
        laterOrder.RecalculateAmount();
        var closedOrder = new Order
        {
            CreateTime = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero),
            PlaceId = place1.Id,
            UserId = waiter.Id,
            Status = CustomerOrderStatus.Closed,
            Items = [new OrderItem { DishId = dishA.Id, Count = 1, UnitPrice = 120m, Status = DishPreparationStatus.Awaiting }]
        };
        closedOrder.RecalculateAmount();
        db.Context.AddRange(earlierOrder, laterOrder, closedOrder);
        db.Context.Entry(closedOrder).Property(o => o.FinishTime).CurrentValue = new DateTimeOffset(2026, 11, 30, 10, 30, 0, TimeSpan.Zero);
        await db.Context.SaveChangesAsync();

        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var page1 = await service.GetPendingDishesAsync(1, 2);
        var page2 = await service.GetPendingDishesAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(i => (i.OrderId, i.DishId)).ToArray())
                .IsEquivalentTo([(earlierOrder.Id, dishA.Id), (earlierOrder.Id, dishB.Id)], CollectionOrdering.Matching);

            await Assert.That(page1.Items[0].DishName).IsEqualTo("Борщ");
            await Assert.That(page1.Items[0].TableNumber).IsEqualTo(1);
            await Assert.That(page1.Items[0].Count).IsEqualTo(2);
            await Assert.That(page1.Items[0].Status).IsEqualTo(DishPreparationStatus.Awaiting);
            await Assert.That(page1.Items[0].NextStatus).IsEqualTo(DishPreparationStatus.Accepted);
            await Assert.That(page1.Items[0].CookerFullName).IsNull();

            await Assert.That(page1.Items[1].DishName).IsEqualTo("Стейк");
            await Assert.That(page1.Items[1].Status).IsEqualTo(DishPreparationStatus.Accepted);
            await Assert.That(page1.Items[1].NextStatus).IsEqualTo(DishPreparationStatus.Ready);
            await Assert.That(page1.Items[1].CookerFullName).IsEqualTo("Іван Кухар");

            await Assert.That(page2.Items.Select(i => (i.OrderId, i.DishId)).ToArray())
                .IsEquivalentTo([(laterOrder.Id, dishA.Id)], CollectionOrdering.Matching);
        }
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task TransitionDishStatusAsync_ReturnsForbiddenForBlankCookerUserId(string cookerId)
    {
        var (orderId, dishId, _) = await SeedOpenOrderWithAwaitingDishAsync();
        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var result = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Forbidden);
    }

    [Test]
    public async Task TransitionDishStatusAsync_ReturnsNotFoundForMissingOrderItem()
    {
        var (_, _, cookerId) = await SeedOpenOrderWithAwaitingDishAsync();
        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var result = await service.TransitionDishStatusAsync(99999, 88888, DishPreparationStatus.Accepted, cookerId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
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
    public async Task TransitionDishStatusAsync_ReturnsConflictOnConcurrencyException()
    {
        var (orderId, dishId, cookerId) = await SeedOpenOrderWithAwaitingDishAsync();
        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        db.FailNextSaveWithConcurrencyException();
        var result = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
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

    [Test]
    public async Task TransitionDishStatusAsync_ToAccepted_ConsumesRecipeIngredientsAndRejectsWhenInsufficient()
    {
        var (orderId, dishId, cookerId) = await SeedOpenOrderWithAwaitingDishAsync();
        var ingUnit = new IngredientUnit { Name = "кілограм" };
        db.Context.IngredientUnits.Add(ingUnit);
        await db.Context.SaveChangesAsync();

        var beef = new Ingredient { Name = "Яловичина", Count = 1.0m, DeliveryDate = new DateOnly(2026, 11, 29), IngredientUnitId = ingUnit.Id };
        db.Context.Ingredients.Add(beef);
        await db.Context.SaveChangesAsync();

        // Order has Count = 2, so 0.6 * 2 = 1.2 > 1.0 (insufficient)
        db.Context.RecipeItems.Add(new RecipeItem { DishId = dishId, IngredientId = beef.Id, Quantity = 0.6m });
        await db.Context.SaveChangesAsync();

        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var insufficient = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);
        var stockAfterReject = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == beef.Id);

        var reloadedBeef = await db.Context.Ingredients.SingleAsync(i => i.Id == beef.Id);
        reloadedBeef.Count = 2.0m;
        await db.Context.SaveChangesAsync();

        var accepted = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);
        var stockAfterAccept = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == beef.Id);

        using (Assert.Multiple())
        {
            await Assert.That(insufficient.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stockAfterReject.Count).IsEqualTo(1.0m);
            await Assert.That(accepted.IsSuccess).IsTrue();
            await Assert.That(stockAfterAccept.Count).IsEqualTo(0.8m);
        }
    }

    [Test]
    public async Task TransitionDishStatusAsync_RejectsOtherCookCompletingAcceptedDishAndClosedOrder()
    {
        var (orderId, dishId, cookerId) = await SeedOpenOrderWithAwaitingDishAsync();
        var cooker2 = new User { Id = "cook-2", UserName = "cook2", Name = "Г", Surname = "Кухар" };
        db.Context.Users.Add(cooker2);
        await db.Context.SaveChangesAsync();

        var service = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);
        await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);

        var otherCookResult = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Ready, cooker2.Id);

        var order = await db.Context.Orders.SingleAsync(o => o.Id == orderId);
        order.Status = CustomerOrderStatus.Closed;
        db.Context.Entry(order).Property(o => o.FinishTime).CurrentValue = new DateTimeOffset(2026, 11, 30, 12, 30, 0, TimeSpan.Zero);
        await db.Context.SaveChangesAsync();
        var closedOrderResult = await service.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Ready, cookerId);

        using (Assert.Multiple())
        {
            await Assert.That(otherCookResult.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(closedOrderResult.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }
}
