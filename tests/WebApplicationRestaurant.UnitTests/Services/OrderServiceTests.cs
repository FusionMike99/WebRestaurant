using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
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
        Category Category,
        DishUnit Unit,
        Place Place,
        Dish Dish,
        User WaiterA,
        User WaiterB,
        User Cooker,
        FakeRestaurantClock Clock,
        InMemoryCartStore CartStore,
        CartService CartService,
        OrderService OrderService,
        KitchenService KitchenService);

    private async Task<OrderFixture> CreateFixtureAsync()
    {
        var clock = new FakeRestaurantClock(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var cartStore = new InMemoryCartStore();
        var cartService = new CartService(cartStore);
        var userService = new FakeWaiterService(["waiter-a", "waiter-b"]);
        var orderService = new OrderService(db.Context, cartService, userService, clock, NullLogger<OrderService>.Instance);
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
        var menuPlan = new MenuPlan
        {
            PlanStartDate = clock.Today.AddDays(-1),
            PlanEndDate = clock.Today.AddDays(1),
            Dishes = [dish]
        };
        db.Context.AddRange(dish, menuPlan);
        await db.Context.SaveChangesAsync();

        return new OrderFixture(category, unit, place, dish, waiterA, waiterB, cooker, clock, cartStore, cartService, orderService, kitchenService);
    }

    private static async Task<int> CreateTwoSteaksOrderAsync(OrderFixture fixture)
    {
        var added = await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        var updated = await fixture.OrderService.UpdateCartItemQuantityAsync(fixture.Dish.Id, 2);
        await Assert.That(added.IsSuccess).IsTrue();
        await Assert.That(updated.IsSuccess).IsTrue();

        var created = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);
        await Assert.That(created.IsSuccess).IsTrue();
        return created.Value;
    }

    [Test]
    public async Task GetCartViewAsync_WhenCartEmpty_ReturnsEmptyList()
    {
        var fixture = await CreateFixtureAsync();

        var view = await fixture.OrderService.GetCartViewAsync();

        await Assert.That(view).IsEmpty();
    }

    [Test]
    public async Task GetCartViewAsync_MapsValidEntriesAndFiltersArchivedMissingAndSubUnitQuantities()
    {
        var fixture = await CreateFixtureAsync();
        var archivedDish = new Dish
        {
            Name = "Архівна страва",
            Weight = 150m,
            Cost = 90m,
            CategoryId = fixture.Category.Id,
            DishUnitId = fixture.Unit.Id,
            IsArchived = true
        };
        var subUnitDish = new Dish
        {
            Name = "Суп",
            Weight = 250m,
            Cost = 80m,
            CategoryId = fixture.Category.Id,
            DishUnitId = fixture.Unit.Id
        };
        db.Context.AddRange(archivedDish, subUnitDish);
        await db.Context.SaveChangesAsync();

        await fixture.CartStore.SaveEntriesAsync(CartService.CustomerOrderCartKey,
        [
            new CartEntryDto(fixture.Dish.Id, 2.9m),
            new CartEntryDto(archivedDish.Id, 2m),
            new CartEntryDto(99999, 1m),
            new CartEntryDto(subUnitDish.Id, 0.5m)
        ]);

        var view = await fixture.OrderService.GetCartViewAsync();

        var item = await Assert.That(view).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(item.DishId).IsEqualTo(fixture.Dish.Id);
            await Assert.That(item.DishName).IsEqualTo("Стейк");
            await Assert.That(item.UnitPrice).IsEqualTo(345.50m);
            await Assert.That(item.Quantity).IsEqualTo(2);
            await Assert.That(item.LineTotal).IsEqualTo(691.00m);
        }
    }

    [Test]
    public async Task AddDishToCartAsync_ReturnsNotFoundForMissingOrArchivedDish()
    {
        var fixture = await CreateFixtureAsync();
        var archivedDish = new Dish
        {
            Name = "Архів",
            Weight = 100m,
            Cost = 50m,
            CategoryId = fixture.Category.Id,
            DishUnitId = fixture.Unit.Id,
            IsArchived = true
        };
        db.Context.Dishes.Add(archivedDish);
        await db.Context.SaveChangesAsync();

        var missing = await fixture.OrderService.AddDishToCartAsync(99999);
        var archived = await fixture.OrderService.AddDishToCartAsync(archivedDish.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archived.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(await fixture.CartService.GetItemsAsync(CartService.CustomerOrderCartKey)).IsEmpty();
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(-3)]
    public async Task UpdateCartItemQuantity_RejectsNonPositiveQuantity(int invalidQty)
    {
        var fixture = await CreateFixtureAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);

        var result = await fixture.OrderService.UpdateCartItemQuantityAsync(fixture.Dish.Id, invalidQty);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task UpdateCartItemQuantity_ReturnsNotFoundWhenDishNotInCart()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.OrderService.UpdateCartItemQuantityAsync(fixture.Dish.Id, 2);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task RemoveFromCart_AndClearCart_ModifyCustomerOrderCart()
    {
        var fixture = await CreateFixtureAsync();
        var secondDish = new Dish { Name = "Салат", Weight = 200m, Cost = 120m, CategoryId = fixture.Category.Id, DishUnitId = fixture.Unit.Id };
        db.Context.Dishes.Add(secondDish);
        var plan = db.Context.MenuPlans.First();
        plan.Dishes.Add(secondDish);
        await db.Context.SaveChangesAsync();

        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        await fixture.OrderService.AddDishToCartAsync(secondDish.Id);

        await fixture.OrderService.RemoveFromCartAsync(fixture.Dish.Id);
        var afterRemove = await Assert.That(await fixture.CartService.GetItemsAsync(CartService.CustomerOrderCartKey)).HasSingleItem();
        await Assert.That(afterRemove.ItemId).IsEqualTo(secondDish.Id);

        await fixture.OrderService.ClearCartAsync();
        await Assert.That(await fixture.CartService.GetItemsAsync(CartService.CustomerOrderCartKey)).IsEmpty();
    }

    [Test]
    public async Task CreateOrderAsync_RejectsEmptyCart()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task CreateOrderAsync_ReturnsForbiddenForBlankWaiterUserId(string waiterId)
    {
        var fixture = await CreateFixtureAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);

        var result = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, waiterId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Forbidden);
    }

    [Test]
    public async Task CreateOrderAsync_RejectsMissingOrArchivedPlace()
    {
        var fixture = await CreateFixtureAsync();
        var archivedPlace = new Place { Number = 99, IsArchived = true };
        db.Context.Places.Add(archivedPlace);
        await db.Context.SaveChangesAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);

        var missingPlaceResult = await fixture.OrderService.CreateOrderAsync(99999, fixture.WaiterA.Id);
        var archivedPlaceResult = await fixture.OrderService.CreateOrderAsync(archivedPlace.Id, fixture.WaiterA.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missingPlaceResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(archivedPlaceResult.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task CreateOrderAsync_RejectsCartEntryWithTruncatedZeroQuantity()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.CartStore.SaveEntriesAsync(CartService.CustomerOrderCartKey, [new CartEntryDto(fixture.Dish.Id, 0.5m)]);

        var result = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task AddDishToCartAsync_AndCreateOrderAsync_RejectDishOutsideActiveMenuPlan()
    {
        var fixture = await CreateFixtureAsync();
        var offMenuDish = new Dish { Name = "Поза меню", Weight = 150m, Cost = 90m, CategoryId = fixture.Category.Id, DishUnitId = fixture.Unit.Id };
        db.Context.Dishes.Add(offMenuDish);
        await db.Context.SaveChangesAsync();

        var addResult = await fixture.OrderService.AddDishToCartAsync(offMenuDish.Id);
        await fixture.CartStore.SaveEntriesAsync(CartService.CustomerOrderCartKey, [new CartEntryDto(offMenuDish.Id, 1m)]);
        var createResult = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);

        using (Assert.Multiple())
        {
            await Assert.That(addResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(createResult.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task CreateOrderAsync_RejectsCartEntryWithArchivedOrMissingDish()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        fixture.Dish.IsArchived = true;
        await db.Context.SaveChangesAsync();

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
            await Assert.That(await fixture.CartService.GetItemsAsync(CartService.CustomerOrderCartKey)).IsEmpty();
            await Assert.That(details.Value.Amount).IsEqualTo(691.00m);
            await Assert.That(line.UnitPrice).IsEqualTo(345.50m);
            await Assert.That(line.LineTotal).IsEqualTo(691.00m);
        }
    }

    [Test]
    public async Task GetWaiterOrdersAsync_ScopesToWaiterOrdersDescendingAndPaginates()
    {
        var fixture = await CreateFixtureAsync();
        var order1 = await CreateTwoSteaksOrderAsync(fixture);

        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        var otherWaiterOrder = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterB.Id);
        await Assert.That(otherWaiterOrder.IsSuccess).IsTrue();

        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        var order2 = await CreateTwoSteaksOrderAsync(fixture);

        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        var order3 = await CreateTwoSteaksOrderAsync(fixture);

        var page1 = await fixture.OrderService.GetWaiterOrdersAsync(fixture.WaiterA.Id, 1, 2);
        var page2 = await fixture.OrderService.GetWaiterOrdersAsync(fixture.WaiterA.Id, 2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(o => o.Id).ToArray())
                .IsEquivalentTo([order3, order2], CollectionOrdering.Matching);
            await Assert.That(page1.Items[0].TableNumber).IsEqualTo(7);
            await Assert.That(page1.Items[0].WaiterFullName).IsEqualTo("А Офіціант");
            await Assert.That(page1.Items[0].ItemsCount).IsEqualTo(1);
            await Assert.That(page1.Items[0].Amount).IsEqualTo(691.00m);
            await Assert.That(page2.Items.Select(o => o.Id).ToArray())
                .IsEquivalentTo([order1], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetOrderDetailsForWaiterAsync_ReturnsNotFoundForMissingOrder()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.OrderService.GetOrderDetailsForWaiterAsync(99999, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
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
    public async Task CloseOrderForWaiterAsync_ReturnsNotFoundForMissingOrder()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.OrderService.CloseOrderForWaiterAsync(99999, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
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
    public async Task CloseOrderForWaiterAsync_RejectsAlreadyClosedOrder()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreateTwoSteaksOrderAsync(fixture);
        await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Accepted, fixture.Cooker.Id);
        await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Ready, fixture.Cooker.Id);

        var firstClose = await fixture.OrderService.CloseOrderForWaiterAsync(orderId, fixture.WaiterA.Id);
        var secondClose = await fixture.OrderService.CloseOrderForWaiterAsync(orderId, fixture.WaiterA.Id);

        using (Assert.Multiple())
        {
            await Assert.That(firstClose.IsSuccess).IsTrue();
            await Assert.That(secondClose.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task CloseOrderForWaiterAsync_ReturnsConflictOnConcurrencyException()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreateTwoSteaksOrderAsync(fixture);
        await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Accepted, fixture.Cooker.Id);
        await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Ready, fixture.Cooker.Id);

        db.FailNextSaveWithConcurrencyException();
        var result = await fixture.OrderService.CloseOrderForWaiterAsync(orderId, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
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
            await Assert.That(closedDetails.Value.FinishTime).IsEqualTo(fixture.Clock.UtcNow);
            await Assert.That(closedDetails.Value.Items[0].CookerFullName).IsEqualTo("В Кухар");
        }
    }

    [Test]
    public async Task CancelOrderForWaiterAsync_CancelsWhenAwaitingAndRejectsAfterAcceptedOrByOtherWaiter()
    {
        var fixture = await CreateFixtureAsync();
        var orderToCancel = await CreateTwoSteaksOrderAsync(fixture);
        var orderInProgress = await CreateTwoSteaksOrderAsync(fixture);

        await fixture.KitchenService.TransitionDishStatusAsync(orderInProgress, fixture.Dish.Id, DishPreparationStatus.Accepted, fixture.Cooker.Id);

        var forbiddenCancel = await fixture.OrderService.CancelOrderForWaiterAsync(orderToCancel, fixture.WaiterB.Id);
        var cancelInProgress = await fixture.OrderService.CancelOrderForWaiterAsync(orderInProgress, fixture.WaiterA.Id);
        var cancelOk = await fixture.OrderService.CancelOrderForWaiterAsync(orderToCancel, fixture.WaiterA.Id);
        var cancelledDetails = await fixture.OrderService.GetOrderDetailsForWaiterAsync(orderToCancel, fixture.WaiterA.Id);

        using (Assert.Multiple())
        {
            await Assert.That(forbiddenCancel.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(cancelInProgress.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(cancelOk.IsSuccess).IsTrue();
            await Assert.That(cancelledDetails.Value!.Status).IsEqualTo(CustomerOrderStatus.Cancelled);
        }
    }

    [Test]
    public async Task CreateOrderAsync_WithIdempotencyKey_ReturnsExistingOrderWithoutDuplicating()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        var key = Guid.NewGuid();

        var first = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id, key);
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        var duplicate = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id, key);

        var count = db.Context.Orders.Count(o => o.IdempotencyKey == key);
        using (Assert.Multiple())
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(duplicate.IsSuccess).IsTrue();
            await Assert.That(duplicate.Value).IsEqualTo(first.Value);
            await Assert.That(count).IsEqualTo(1);
        }
    }

    [Test]
    public async Task UpdateCartItemQuantityAsync_RejectsOverMaxDishQuantity()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);

        var tooMany = await fixture.OrderService.UpdateCartItemQuantityAsync(fixture.Dish.Id, 1001);

        await Assert.That(tooMany.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CancelOrderForWaiterAsync_RejectsOrderWithNoItems()
    {
        var fixture = await CreateFixtureAsync();
        var emptyOrder = new Order
        {
            CreateTime = fixture.Clock.UtcNow,
            PlaceId = fixture.Place.Id,
            UserId = fixture.WaiterA.Id,
            Status = CustomerOrderStatus.Open
        };
        db.Context.Orders.Add(emptyOrder);
        await db.Context.SaveChangesAsync();

        var result = await fixture.OrderService.CancelOrderForWaiterAsync(emptyOrder.Id, fixture.WaiterA.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task AddDishAndCreateOrder_RejectsDishWithArchivedIngredient_AndAggregatesCartDuplicates()
    {
        var fixture = await CreateFixtureAsync();
        var ingUnit = new IngredientUnit { Name = "кг" };
        db.Context.IngredientUnits.Add(ingUnit);
        await db.Context.SaveChangesAsync();

        var archivedIng = new Ingredient
        {
            Name = "Архівний інгредієнт",
            Count = 5m,
            DeliveryDate = fixture.Clock.Today,
            IngredientUnitId = ingUnit.Id,
            IsArchived = true
        };
        db.Context.Ingredients.Add(archivedIng);
        await db.Context.SaveChangesAsync();

        var blockedDish = new Dish
        {
            Name = "Недоступна страва",
            Weight = 150m,
            Cost = 99m,
            CategoryId = fixture.Category.Id,
            DishUnitId = fixture.Unit.Id,
            RecipeItems = [new RecipeItem { IngredientId = archivedIng.Id, Quantity = 0.1m }]
        };
        var plan = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(
            db.Context.MenuPlans.Include(mp => mp.Dishes));
        plan.Dishes.Add(blockedDish);
        await db.Context.SaveChangesAsync();

        var addBlocked = await fixture.OrderService.AddDishToCartAsync(blockedDish.Id);

        await fixture.CartStore.SaveEntriesAsync(CartService.CustomerOrderCartKey, [new CartEntryDto(blockedDish.Id, 1m)]);
        var createBlocked = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);

        await fixture.CartStore.SaveEntriesAsync(CartService.CustomerOrderCartKey,
        [
            new CartEntryDto(fixture.Dish.Id, 1m),
            new CartEntryDto(fixture.Dish.Id, 2m)
        ]);
        var createdAggregated = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);
        var order = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Context.Orders.AsNoTracking().Include(o => o.Items), o => o.Id == createdAggregated.Value);

        using (Assert.Multiple())
        {
            await Assert.That(addBlocked.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(createBlocked.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(createdAggregated.IsSuccess).IsTrue();
            await Assert.That(order.Items.Single().Count).IsEqualTo(3);
            await Assert.That(order.Amount).IsEqualTo(fixture.Dish.Cost * 3);
        }
    }

    [Test]
    public async Task CreateOrderAsync_WhenCartClearThrowsAfterCommit_StillReturnsOk()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.OrderService.AddDishToCartAsync(fixture.Dish.Id);
        fixture.CartStore.ThrowOnClear = true;

        var created = await fixture.OrderService.CreateOrderAsync(fixture.Place.Id, fixture.WaiterA.Id);
        var persistedCount = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(
            db.Context.Orders.AsNoTracking(), o => o.Id == created.Value);

        using (Assert.Multiple())
        {
            await Assert.That(created.IsSuccess).IsTrue();
            await Assert.That(persistedCount).IsEqualTo(1);
        }
    }

    [Test]
    public async Task ReassignAndAdminOrderOperations_EnforceOwnershipAndWorkflowRules()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreateTwoSteaksOrderAsync(fixture);
        var secondOrderId = await CreateTwoSteaksOrderAsync(fixture);

        var wrongOwnerHandover = await fixture.OrderService.ReassignOrderByWaiterAsync(orderId, fixture.WaiterB.Id, fixture.WaiterA.Id);
        var nonWaiterHandover = await fixture.OrderService.ReassignOrderByWaiterAsync(orderId, fixture.WaiterA.Id, fixture.Cooker.Id);
        var validHandover = await fixture.OrderService.ReassignOrderByWaiterAsync(orderId, fixture.WaiterA.Id, fixture.WaiterB.Id);

        var oldWaiterView = await fixture.OrderService.GetOrderDetailsForWaiterAsync(orderId, fixture.WaiterA.Id);
        var newWaiterView = await fixture.OrderService.GetOrderDetailsForWaiterAsync(orderId, fixture.WaiterB.Id);

        var adminFilteredOpen = await fixture.OrderService.GetAllOrdersAsync(CustomerOrderStatus.Open, 1, 20);
        var adminReassign = await fixture.OrderService.ReassignOrderForAdminAsync(orderId, fixture.WaiterA.Id, "admin-res-1");

        await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Accepted, fixture.Cooker.Id);
        await fixture.KitchenService.TransitionDishStatusAsync(orderId, fixture.Dish.Id, DishPreparationStatus.Ready, fixture.Cooker.Id);
        var adminClose = await fixture.OrderService.CloseOrderForAdminAsync(orderId, "admin-res-1");
        var closedHandover = await fixture.OrderService.ReassignOrderByWaiterAsync(orderId, fixture.WaiterA.Id, fixture.WaiterB.Id);

        var adminCancel = await fixture.OrderService.CancelOrderForAdminAsync(secondOrderId, "admin-res-1");
        var adminFilteredCancelled = await fixture.OrderService.GetAllOrdersAsync(CustomerOrderStatus.Cancelled, 1, 20);

        using (Assert.Multiple())
        {
            await Assert.That(wrongOwnerHandover.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(nonWaiterHandover.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(validHandover.IsSuccess).IsTrue();
            await Assert.That(oldWaiterView.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(newWaiterView.IsSuccess).IsTrue();
            await Assert.That(adminFilteredOpen.TotalCount).IsEqualTo(2);
            await Assert.That(adminReassign.IsSuccess).IsTrue();
            await Assert.That(adminClose.IsSuccess).IsTrue();
            await Assert.That(closedHandover.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(adminCancel.IsSuccess).IsTrue();
            await Assert.That(adminFilteredCancelled.Items.Select(o => o.Id)).Contains(secondOrderId);
        }
    }

    private sealed class FakeWaiterService(IEnumerable<string> waiterIds) : WebApplicationRestaurant.Application.Abstractions.IUserManagementService
    {
        private readonly HashSet<string> _waiters = new(waiterIds, StringComparer.Ordinal);

        public Task<bool> IsWaiterAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_waiters.Contains(userId));

        public Task<PagedResult<UserListItemDto>> GetUsersAsync(int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserEditDto?> GetUserForEditAsync(string id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<WaiterOptionDto>> GetWaitersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result<string>> CreateUserAsync(CreateUserDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> UpdateUserAsync(UserEditDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeleteUserAsync(string id, string? actorUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeactivateUserAsync(string id, string? actorUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> ActivateUserAsync(string id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> ResetPasswordAsync(AdminResetPasswordDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> UnlockUserAsync(string id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> CreateRoleAsync(string roleName, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeleteRoleAsync(string roleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserRolesEditDto?> GetUserRolesAsync(string userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> UpdateUserRolesAsync(string userId, IReadOnlyCollection<string> roles, string? actorUserId = null, CancellationToken cancellationToken = default, string? concurrencyStamp = null) => throw new NotImplementedException();
    }
}
