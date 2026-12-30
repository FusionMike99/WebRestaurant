using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class IngredientOrderServiceTests(SqliteTestDb db)
{
    private sealed record ProcurementFixture(
        IngredientUnit Unit,
        Ingredient Ingredient,
        User Cooker,
        FakeRestaurantClock Clock,
        InMemoryCartStore CartStore,
        CartService CartService,
        IngredientOrderService Service);

    private async Task<ProcurementFixture> CreateFixtureAsync()
    {
        var clock = new FakeRestaurantClock(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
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

        return new ProcurementFixture(unit, ingredient, cooker, clock, cartStore, cartService, service);
    }

    private static async Task<int> CreatePotatoOrderAsync(ProcurementFixture fixture, DateOnly? orderDate = null)
    {
        var added = await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);
        var updated = await fixture.Service.UpdateCartItemQuantityAsync(fixture.Ingredient.Id, 4.5m);
        await Assert.That(added.IsSuccess).IsTrue();
        await Assert.That(updated.IsSuccess).IsTrue();

        var created = await fixture.Service.CreateOrderAsync(orderDate ?? new DateOnly(2026, 12, 1), fixture.Cooker.Id);
        await Assert.That(created.IsSuccess).IsTrue();
        return created.Value;
    }

    [Test]
    public async Task GetCartViewAsync_WhenCartEmpty_ReturnsEmptyList()
    {
        var fixture = await CreateFixtureAsync();

        var view = await fixture.Service.GetCartViewAsync();

        await Assert.That(view).IsEmpty();
    }

    [Test]
    public async Task GetCartViewAsync_MapsValidEntriesAndFiltersArchivedMissingAndNonPositiveQuantities()
    {
        var fixture = await CreateFixtureAsync();
        var archived = new Ingredient
        {
            Name = "Архівний",
            Count = 2m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = fixture.Unit.Id,
            IsArchived = true
        };
        var zeroQtyIngredient = new Ingredient
        {
            Name = "Сіль",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = fixture.Unit.Id
        };
        db.Context.AddRange(archived, zeroQtyIngredient);
        await db.Context.SaveChangesAsync();

        await fixture.CartStore.SaveEntriesAsync(CartService.IngredientOrderCartKey,
        [
            new CartEntryDto(fixture.Ingredient.Id, 2.75m),
            new CartEntryDto(archived.Id, 3m),
            new CartEntryDto(99999, 1m),
            new CartEntryDto(zeroQtyIngredient.Id, 0m)
        ]);

        var view = await fixture.Service.GetCartViewAsync();

        var item = await Assert.That(view).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(item.IngredientId).IsEqualTo(fixture.Ingredient.Id);
            await Assert.That(item.IngredientName).IsEqualTo("Картопля");
            await Assert.That(item.UnitName).IsEqualTo("кілограм");
            await Assert.That(item.Quantity).IsEqualTo(2.75m);
        }
    }

    [Test]
    public async Task AddIngredientToCartAsync_ReturnsNotFoundForMissingOrArchivedIngredient()
    {
        var fixture = await CreateFixtureAsync();
        var archived = new Ingredient
        {
            Name = "Архів",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = fixture.Unit.Id,
            IsArchived = true
        };
        db.Context.Ingredients.Add(archived);
        await db.Context.SaveChangesAsync();

        var missing = await fixture.Service.AddIngredientToCartAsync(99999);
        var archivedResult = await fixture.Service.AddIngredientToCartAsync(archived.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(await fixture.CartService.GetItemsAsync(CartService.IngredientOrderCartKey)).IsEmpty();
        }
    }

    [Test]
    [Arguments(0d)]
    [Arguments(-1.5d)]
    public async Task UpdateCartItemQuantity_RejectsNonPositiveQuantity(double invalidQty)
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);

        var result = await fixture.Service.UpdateCartItemQuantityAsync(fixture.Ingredient.Id, (decimal)invalidQty);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task UpdateCartItemQuantity_ReturnsNotFoundWhenIngredientNotInCart()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.Service.UpdateCartItemQuantityAsync(fixture.Ingredient.Id, 2m);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task RemoveFromCart_AndClearCart_ModifyIngredientOrderCart()
    {
        var fixture = await CreateFixtureAsync();
        var secondIngredient = new Ingredient
        {
            Name = "Морква",
            Count = 5m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = fixture.Unit.Id
        };
        db.Context.Ingredients.Add(secondIngredient);
        await db.Context.SaveChangesAsync();

        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);
        await fixture.Service.AddIngredientToCartAsync(secondIngredient.Id);

        await fixture.Service.RemoveFromCartAsync(fixture.Ingredient.Id);
        var afterRemove = await Assert.That(await fixture.CartService.GetItemsAsync(CartService.IngredientOrderCartKey)).HasSingleItem();
        await Assert.That(afterRemove.ItemId).IsEqualTo(secondIngredient.Id);

        await fixture.Service.ClearCartAsync();
        await Assert.That(await fixture.CartService.GetItemsAsync(CartService.IngredientOrderCartKey)).IsEmpty();
    }

    [Test]
    public async Task CreateOrderAsync_RejectsEmptyCart()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.Service.CreateOrderAsync(new DateOnly(2026, 12, 1), fixture.Cooker.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task CreateOrderAsync_ReturnsForbiddenForBlankCookerUserId(string cookerId)
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);

        var result = await fixture.Service.CreateOrderAsync(new DateOnly(2026, 12, 1), cookerId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Forbidden);
    }

    [Test]
    public async Task CreateOrderAsync_RejectsNonPositiveCartQuantity()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.CartStore.SaveEntriesAsync(CartService.IngredientOrderCartKey, [new CartEntryDto(fixture.Ingredient.Id, 0m)]);

        var result = await fixture.Service.CreateOrderAsync(new DateOnly(2026, 12, 1), fixture.Cooker.Id);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreateOrderAsync_RejectsArchivedOrMissingIngredientInCart()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);
        fixture.Ingredient.IsArchived = true;
        await db.Context.SaveChangesAsync();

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
            await Assert.That(await fixture.CartService.GetItemsAsync(CartService.IngredientOrderCartKey)).IsEmpty();
        }
    }

    [Test]
    public async Task GetOrdersPageAsync_OrdersByCreateDateDescendingAndPaginates()
    {
        var fixture = await CreateFixtureAsync();
        var order1 = await CreatePotatoOrderAsync(fixture, new DateOnly(2026, 12, 1));

        fixture.Clock.Advance(TimeSpan.FromHours(1));
        var order2 = await CreatePotatoOrderAsync(fixture, new DateOnly(2026, 12, 2));

        fixture.Clock.Advance(TimeSpan.FromHours(1));
        var order3 = await CreatePotatoOrderAsync(fixture, new DateOnly(2026, 12, 3));

        var page1 = await fixture.Service.GetOrdersPageAsync(1, 2);
        var page2 = await fixture.Service.GetOrdersPageAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(o => o.Id).ToArray())
                .IsEquivalentTo([order3, order2], CollectionOrdering.Matching);
            await Assert.That(page1.Items[0].OrderDate).IsEqualTo(new DateOnly(2026, 12, 3));
            await Assert.That(page1.Items[0].Status).IsEqualTo(IngredientOrderStatus.Open);
            await Assert.That(page1.Items[0].CookerFullName).IsEqualTo("Максим Кухар");
            await Assert.That(page1.Items[0].ItemsCount).IsEqualTo(1);
            await Assert.That(page2.Items.Select(o => o.Id).ToArray())
                .IsEquivalentTo([order1], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetOrderDetailsAsync_ReturnsItemsSortedByNameAndNullWhenMissing()
    {
        var fixture = await CreateFixtureAsync();
        var flour = new Ingredient
        {
            Name = "Борошно",
            Count = 5m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = fixture.Unit.Id
        };
        db.Context.Ingredients.Add(flour);
        await db.Context.SaveChangesAsync();

        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);
        await fixture.Service.AddIngredientToCartAsync(flour.Id);
        await fixture.Service.UpdateCartItemQuantityAsync(flour.Id, 2.5m);
        var created = await fixture.Service.CreateOrderAsync(new DateOnly(2026, 12, 4), fixture.Cooker.Id);
        await Assert.That(created.IsSuccess).IsTrue();

        var details = await fixture.Service.GetOrderDetailsAsync(created.Value);
        var missing = await fixture.Service.GetOrderDetailsAsync(99999);

        await Assert.That(details).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(details!.Id).IsEqualTo(created.Value);
            await Assert.That(details.OrderDate).IsEqualTo(new DateOnly(2026, 12, 4));
            await Assert.That(details.Status).IsEqualTo(IngredientOrderStatus.Open);
            await Assert.That(details.CookerFullName).IsEqualTo("Максим Кухар");
            await Assert.That(details.Items.Select(i => i.IngredientName).ToArray())
                .IsEquivalentTo(["Борошно", "Картопля"], CollectionOrdering.Matching);
            await Assert.That(details.Items[0].UnitName).IsEqualTo("кілограм");
            await Assert.That(details.Items[0].Count).IsEqualTo(2.5m);
        }
    }

    [Test]
    public async Task CloseOrderAndReplenishStockAsync_ReturnsNotFoundForMissingOrder()
    {
        var fixture = await CreateFixtureAsync();

        var result = await fixture.Service.CloseOrderAndReplenishStockAsync(99999);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task CloseOrderAndReplenishStockAsync_ReturnsConflictOnConcurrencyException()
    {
        var fixture = await CreateFixtureAsync();
        var orderId = await CreatePotatoOrderAsync(fixture);

        db.FailNextSaveWithConcurrencyException();
        var result = await fixture.Service.CloseOrderAndReplenishStockAsync(orderId);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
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

    [Test]
    public async Task CreateOrderAsync_WithIdempotencyKey_DeduplicatesOrdersAndValidatesDateRange()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);

        var tooOldDate = await fixture.Service.CreateOrderAsync(fixture.Clock.Today.AddDays(-8), fixture.Cooker.Id, Guid.NewGuid());
        var tooFarDate = await fixture.Service.CreateOrderAsync(fixture.Clock.Today.AddYears(1).AddDays(1), fixture.Cooker.Id, Guid.NewGuid());

        var key = Guid.NewGuid();
        var first = await fixture.Service.CreateOrderAsync(fixture.Clock.Today, fixture.Cooker.Id, key);
        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);
        var duplicate = await fixture.Service.CreateOrderAsync(fixture.Clock.Today, fixture.Cooker.Id, key);

        var overLimit = await fixture.Service.UpdateCartItemQuantityAsync(fixture.Ingredient.Id, 100_000.001m);

        using (Assert.Multiple())
        {
            await Assert.That(tooOldDate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(tooFarDate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(duplicate.IsSuccess).IsTrue();
            await Assert.That(duplicate.Value).IsEqualTo(first.Value);
            await Assert.That(overLimit.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task CloseOrderAndReplenishStockAsync_RejectsArchivedIngredientAndStockOverflow()
    {
        var fixture = await CreateFixtureAsync();
        var archivedIngOrderId = await CreatePotatoOrderAsync(fixture);
        fixture.Ingredient.IsArchived = true;
        await db.Context.SaveChangesAsync();

        var archivedResult = await fixture.Service.CloseOrderAndReplenishStockAsync(archivedIngOrderId);

        fixture.Ingredient.IsArchived = false;
        fixture.Ingredient.Count = Ingredient.MaxStockCount - 1m;
        await db.Context.SaveChangesAsync();

        var overflowResult = await fixture.Service.CloseOrderAndReplenishStockAsync(archivedIngOrderId);

        using (Assert.Multiple())
        {
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(overflowResult.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task UpdateCartItemQuantity_RejectsSubMilliAndExcessDecimalPrecision()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.Service.AddIngredientToCartAsync(fixture.Ingredient.Id);

        var subMilli = await fixture.Service.UpdateCartItemQuantityAsync(fixture.Ingredient.Id, 0.0001m);
        var fourDecimals = await fixture.Service.UpdateCartItemQuantityAsync(fixture.Ingredient.Id, 1.2345m);

        using (Assert.Multiple())
        {
            await Assert.That(subMilli.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(fourDecimals.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task CancelOrderAsync_TransitionsOpenToCancelled_AndRejectsDoubleOrClosedCancel()
    {
        var fixture = await CreateFixtureAsync();
        var openOrderId = await CreatePotatoOrderAsync(fixture);
        var toCloseOrderId = await CreatePotatoOrderAsync(fixture);
        await fixture.Service.CloseOrderAndReplenishStockAsync(toCloseOrderId);

        var stockBefore = (await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == fixture.Ingredient.Id)).Count;
        var cancelled = await fixture.Service.CancelOrderAsync(openOrderId);
        var doubleCancel = await fixture.Service.CancelOrderAsync(openOrderId);
        var cancelClosed = await fixture.Service.CancelOrderAsync(toCloseOrderId);
        var persisted = await db.Context.OrderIngredients.AsNoTracking().SingleAsync(o => o.Id == openOrderId);
        var stockAfter = (await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == fixture.Ingredient.Id)).Count;

        using (Assert.Multiple())
        {
            await Assert.That(cancelled.IsSuccess).IsTrue();
            await Assert.That(persisted.Status).IsEqualTo(IngredientOrderStatus.Cancelled);
            await Assert.That(doubleCancel.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(cancelClosed.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stockAfter).IsEqualTo(stockBefore);
        }
    }

    [Test]
    public async Task CreateOrderAsync_AggregatesDuplicateCartEntries()
    {
        var fixture = await CreateFixtureAsync();
        await fixture.CartStore.SaveEntriesAsync(CartService.IngredientOrderCartKey,
        [
            new CartEntryDto(fixture.Ingredient.Id, 1.25m),
            new CartEntryDto(fixture.Ingredient.Id, 2.50m)
        ]);

        var created = await fixture.Service.CreateOrderAsync(fixture.Clock.Today, fixture.Cooker.Id);
        var details = await fixture.Service.GetOrderDetailsAsync(created.Value);

        var item = await Assert.That(details!.Items).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(created.IsSuccess).IsTrue();
            await Assert.That(item.Count).IsEqualTo(3.75m);
        }
    }
}
