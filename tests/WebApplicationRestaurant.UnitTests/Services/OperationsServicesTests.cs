using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;
using Xunit;

namespace WebApplicationRestaurant.UnitTests.Services;

public sealed class OperationsServicesTests
{
    [Fact]
    public void CartService_AddUpdateRemoveClear_ValidatesPositiveQuantity()
    {
        var store = new InMemoryCartStore();
        var service = new CartService(store);

        Assert.True(service.AddOrIncrement("k", 10, 1m).IsSuccess);
        Assert.True(service.AddOrIncrement("k", 10, 2m).IsSuccess);
        Assert.Equal(3m, Assert.Single(service.GetItems("k")).Quantity);

        Assert.Equal(ResultStatus.ValidationError, service.UpdateQuantity("k", 10, 0m).Status);
        Assert.Equal(ResultStatus.ValidationError, service.UpdateQuantity("k", 10, -2m).Status);
        Assert.True(service.UpdateQuantity("k", 10, 5m).IsSuccess);
        Assert.Equal(5m, Assert.Single(service.GetItems("k")).Quantity);

        service.Remove("k", 10);
        Assert.Empty(service.GetItems("k"));

        service.AddOrIncrement("k", 20, 1m);
        service.Clear("k");
        Assert.Empty(service.GetItems("k"));
    }

    [Fact]
    public async Task OrderService_CalculatesAmountClearsCartEnforcesOwnershipAndClosesWhenReady()
    {
        await using var db = new SqliteTestDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var cartStore = new InMemoryCartStore();
        var cartService = new CartService(cartStore);
        var orderService = new OrderService(db.Context, cartService, clock, NullLogger<OrderService>.Instance);
        var kitchenService = new KitchenService(db.Context, NullLogger<KitchenService>.Instance);

        var cat = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        var place = new Place { Number = 7 };
        var waiterA = new User { Id = "waiter-a", UserName = "waiterA", Name = "А", Surname = "Офіціант" };
        var waiterB = new User { Id = "waiter-b", UserName = "waiterB", Name = "Б", Surname = "Офіціант" };
        var cooker = new User { Id = "cook-1", UserName = "cook1", Name = "В", Surname = "Кухар" };
        db.Context.AddRange(cat, unit, place, waiterA, waiterB, cooker);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Стейк", Weight = 300m, Cost = 345.50m, CategoryId = cat.Id, DishUnitId = unit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        // Empty cart rejected
        var emptyOrder = await orderService.CreateOrderAsync(place.Id, waiterA.Id);
        Assert.Equal(ResultStatus.ValidationError, emptyOrder.Status);

        // Add 2x dish to cart and create order
        Assert.True((await orderService.AddDishToCartAsync(dish.Id)).IsSuccess);
        Assert.True(orderService.UpdateCartItemQuantity(dish.Id, 2).IsSuccess);

        var created = await orderService.CreateOrderAsync(place.Id, waiterA.Id);
        Assert.True(created.IsSuccess);

        // Cart must be cleared after creation
        Assert.Empty(cartService.GetItems(CartService.CustomerOrderCartKey));

        // IDOR check: waiterB cannot view or close waiterA's order
        var forbiddenDetails = await orderService.GetOrderDetailsForWaiterAsync(created.Value, waiterB.Id);
        var forbiddenClose = await orderService.CloseOrderForWaiterAsync(created.Value, waiterB.Id);
        Assert.Equal(ResultStatus.Forbidden, forbiddenDetails.Status);
        Assert.Equal(ResultStatus.Forbidden, forbiddenClose.Status);

        // Server-side Amount and UnitPrice verification
        var details = await orderService.GetOrderDetailsForWaiterAsync(created.Value, waiterA.Id);
        Assert.True(details.IsSuccess);
        Assert.Equal(691.00m, details.Value!.Amount);
        var line = Assert.Single(details.Value.Items);
        Assert.Equal(345.50m, line.UnitPrice);
        Assert.Equal(691.00m, line.LineTotal);

        // Cannot close while dish is not Ready
        var unreadyClose = await orderService.CloseOrderForWaiterAsync(created.Value, waiterA.Id);
        Assert.Equal(ResultStatus.ValidationError, unreadyClose.Status);

        // Kitchen invalid skip Awaiting -> Ready rejected
        var invalidSkip = await kitchenService.TransitionDishStatusAsync(created.Value, dish.Id, DishPreparationStatus.Ready, cooker.Id);
        Assert.Equal(ResultStatus.ValidationError, invalidSkip.Status);

        // Valid kitchen transitions Awaiting -> Accepted -> Ready assign CookerUserId
        Assert.True((await kitchenService.TransitionDishStatusAsync(created.Value, dish.Id, DishPreparationStatus.Accepted, cooker.Id)).IsSuccess);
        Assert.True((await kitchenService.TransitionDishStatusAsync(created.Value, dish.Id, DishPreparationStatus.Ready, cooker.Id)).IsSuccess);

        var pending = await kitchenService.GetPendingDishesAsync(1, 20);
        Assert.Empty(pending.Items);

        // Now waiterA can close order
        clock.Advance(TimeSpan.FromMinutes(25));
        var closeOk = await orderService.CloseOrderForWaiterAsync(created.Value, waiterA.Id);
        Assert.True(closeOk.IsSuccess);

        var closedDetails = await orderService.GetOrderDetailsForWaiterAsync(created.Value, waiterA.Id);
        Assert.Equal(CustomerOrderStatus.Closed, closedDetails.Value!.Status);
        Assert.Equal(clock.GetUtcNow(), closedDetails.Value.FinishTime);
        Assert.Equal("В Кухар", closedDetails.Value.Items[0].CookerFullName);
    }

    [Fact]
    public async Task IngredientOrderService_CreatesOrderClearsCartAndReplenishesStockOnClose()
    {
        await using var db = new SqliteTestDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        var cartStore = new InMemoryCartStore();
        var cartService = new CartService(cartStore);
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

        // Empty cart rejected
        var empty = await service.CreateOrderAsync(new DateOnly(2026, 12, 1), cooker.Id);
        Assert.Equal(ResultStatus.ValidationError, empty.Status);

        Assert.True((await service.AddIngredientToCartAsync(ingredient.Id)).IsSuccess);
        Assert.True(service.UpdateCartItemQuantity(ingredient.Id, 4.5m).IsSuccess);

        var created = await service.CreateOrderAsync(new DateOnly(2026, 12, 1), cooker.Id);
        Assert.True(created.IsSuccess);
        Assert.Empty(cartService.GetItems(CartService.IngredientOrderCartKey));

        // Close order atomically replenishes ingredient count and updates delivery date
        var closed = await service.CloseOrderAndReplenishStockAsync(created.Value);
        Assert.True(closed.IsSuccess);

        var replenished = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredient.Id);
        Assert.Equal(14.5m, replenished.Count);
        Assert.Equal(new DateOnly(2026, 11, 30), replenished.DeliveryDate);

        // Double close rejected and does not double-replenish
        var secondClose = await service.CloseOrderAndReplenishStockAsync(created.Value);
        Assert.Equal(ResultStatus.ValidationError, secondClose.Status);

        var afterSecond = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredient.Id);
        Assert.Equal(14.5m, afterSecond.Count);
    }
}
