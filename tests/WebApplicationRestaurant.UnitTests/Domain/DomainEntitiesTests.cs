using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.UnitTests.Domain;

public sealed class DomainEntitiesTests
{
    [Test]
    public async Task Order_RecalculateAmount_SumsUnitPriceTimesCountWithDecimalPrecision()
    {
        var order = new Order
        {
            Items =
            [
                new OrderItem { DishId = 1, Count = 2, UnitPrice = 125.50m },
                new OrderItem { DishId = 2, Count = 3, UnitPrice = 49.99m }
            ]
        };

        order.RecalculateAmount();

        await Assert.That(order.Amount).IsEqualTo(400.97m);
    }

    [Test]
    public async Task Order_TryClose_RejectsWhenUnreadyItemsExist()
    {
        var order = new Order
        {
            Status = CustomerOrderStatus.Open,
            Items =
            [
                new OrderItem { DishId = 1, Status = DishPreparationStatus.Ready },
                new OrderItem { DishId = 2, Status = DishPreparationStatus.Accepted }
            ]
        };

        var closed = order.TryClose(new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero));

        using (Assert.Multiple())
        {
            await Assert.That(closed).IsFalse();
            await Assert.That(order.CountUnreadyItems()).IsEqualTo(1);
            await Assert.That(order.Status).IsEqualTo(CustomerOrderStatus.Open);
            await Assert.That(order.FinishTime).IsNull();
        }
    }

    [Test]
    public async Task Order_TryClose_SucceedsWhenAllReady()
    {
        var closedAt = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        var order = new Order
        {
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = 1, Status = DishPreparationStatus.Ready }]
        };

        var closed = order.TryClose(closedAt);

        using (Assert.Multiple())
        {
            await Assert.That(closed).IsTrue();
            await Assert.That(order.Status).IsEqualTo(CustomerOrderStatus.Closed);
            await Assert.That(order.FinishTime).IsEqualTo(closedAt);
        }
    }

    [Test]
    public async Task Order_TryClose_RejectsSecondCloseAndPreservesOriginalFinishTime()
    {
        var closedAt = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        var order = new Order
        {
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = 1, Status = DishPreparationStatus.Ready }]
        };
        order.TryClose(closedAt);

        var secondClose = order.TryClose(closedAt.AddMinutes(5));

        using (Assert.Multiple())
        {
            await Assert.That(secondClose).IsFalse();
            await Assert.That(order.Status).IsEqualTo(CustomerOrderStatus.Closed);
            await Assert.That(order.FinishTime).IsEqualTo(closedAt);
        }
    }

    [Test]
    [Arguments(DishPreparationStatus.Awaiting, DishPreparationStatus.Accepted, true)]
    [Arguments(DishPreparationStatus.Accepted, DishPreparationStatus.Ready, true)]
    [Arguments(DishPreparationStatus.Awaiting, DishPreparationStatus.Ready, false)]
    [Arguments(DishPreparationStatus.Ready, DishPreparationStatus.Accepted, false)]
    [Arguments(DishPreparationStatus.Ready, DishPreparationStatus.Awaiting, false)]
    [Arguments(DishPreparationStatus.Accepted, DishPreparationStatus.Awaiting, false)]
    public async Task DishPreparationStatusTransitions_EnforcesStateMachine(
        DishPreparationStatus from,
        DishPreparationStatus to,
        bool expected)
    {
        await Assert.That(DishPreparationStatusTransitions.CanTransition(from, to)).IsEqualTo(expected);
    }

    [Test]
    public async Task OrderItem_TryTransitionStatus_RejectsBlankCooker()
    {
        var item = new OrderItem { Status = DishPreparationStatus.Awaiting };

        var transitioned = item.TryTransitionStatus(DishPreparationStatus.Accepted, "   ");

        using (Assert.Multiple())
        {
            await Assert.That(transitioned).IsFalse();
            await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Awaiting);
            await Assert.That(item.CookerUserId).IsNull();
        }
    }

    [Test]
    public async Task OrderItem_TryTransitionStatus_AdvancesThroughStatesAndAssignsCooker()
    {
        var item = new OrderItem { Status = DishPreparationStatus.Awaiting };

        var accepted = item.TryTransitionStatus(DishPreparationStatus.Accepted, "cook-1");
        using (Assert.Multiple())
        {
            await Assert.That(accepted).IsTrue();
            await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Accepted);
            await Assert.That(item.CookerUserId).IsEqualTo("cook-1");
        }

        var readyByOtherCook = item.TryTransitionStatus(DishPreparationStatus.Ready, "cook-2");
        using (Assert.Multiple())
        {
            await Assert.That(readyByOtherCook).IsFalse();
            await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Accepted);
            await Assert.That(item.CookerUserId).IsEqualTo("cook-1");
        }

        var ready = item.TryTransitionStatus(DishPreparationStatus.Ready, "cook-1");
        using (Assert.Multiple())
        {
            await Assert.That(ready).IsTrue();
            await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Ready);
            await Assert.That(item.CookerUserId).IsEqualTo("cook-1");
            await Assert.That(DishPreparationStatusTransitions.NextStatus(item.Status)).IsNull();
        }
    }

    [Test]
    public async Task Ingredient_Consume_SubtractsQuantityAndRejectsNonPositiveOrInsufficient()
    {
        var ingredient = new Ingredient { Count = 5m };

        ingredient.Consume(1.5m);
        await Assert.That(ingredient.Count).IsEqualTo(3.5m);

        await Assert.That(() => ingredient.Consume(0m)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => ingredient.Consume(4m)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Order_TryCancel_SucceedsOnlyWhenOpenAndAllItemsAwaiting()
    {
        var cancelledAt = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
        var awaitingOrder = new Order
        {
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = 1, Status = DishPreparationStatus.Awaiting }]
        };
        var inProgressOrder = new Order
        {
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = 1, Status = DishPreparationStatus.Accepted }]
        };

        var cancelledOk = awaitingOrder.TryCancel(cancelledAt);
        var cancelledFail = inProgressOrder.TryCancel(cancelledAt);

        using (Assert.Multiple())
        {
            await Assert.That(cancelledOk).IsTrue();
            await Assert.That(awaitingOrder.Status).IsEqualTo(CustomerOrderStatus.Cancelled);
            await Assert.That(awaitingOrder.FinishTime).IsEqualTo(cancelledAt);
            await Assert.That(cancelledFail).IsFalse();
            await Assert.That(inProgressOrder.Status).IsEqualTo(CustomerOrderStatus.Open);
        }
    }

    [Test]
    public async Task Ingredient_Replenish_AddsQuantityAndUpdatesDeliveryDate()
    {
        var ingredient = new Ingredient
        {
            Count = 2.5m,
            DeliveryDate = new DateOnly(2026, 11, 1)
        };
        var newDate = new DateOnly(2026, 11, 30);

        ingredient.Replenish(3.75m, newDate);

        using (Assert.Multiple())
        {
            await Assert.That(ingredient.Count).IsEqualTo(6.25m);
            await Assert.That(ingredient.DeliveryDate).IsEqualTo(newDate);
        }
    }

    [Test]
    [Arguments(0d)]
    [Arguments(-1.5d)]
    public async Task Ingredient_Replenish_ThrowsOnNonPositiveQuantity(double invalidQty)
    {
        var ingredient = new Ingredient { Count = 5m };

        await Assert.That(() => ingredient.Replenish((decimal)invalidQty, new DateOnly(2026, 11, 30)))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    [Arguments(2026, 12, 1, 2026, 12, 7, true)]
    [Arguments(2026, 12, 10, 2026, 12, 5, false)]
    public async Task MenuPlan_HasValidDateRange_ReturnsExpectedResult(
        int startYear, int startMonth, int startDay,
        int endYear, int endMonth, int endDay,
        bool expected)
    {
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(startYear, startMonth, startDay),
            PlanEndDate = new DateOnly(endYear, endMonth, endDay)
        };

        await Assert.That(plan.HasValidDateRange()).IsEqualTo(expected);
    }

    [Test]
    [Arguments(2026, 12, 7, 2026, 12, 10, true)]
    [Arguments(2026, 11, 25, 2026, 12, 1, true)]
    [Arguments(2026, 12, 8, 2026, 12, 14, false)]
    [Arguments(2026, 11, 20, 2026, 11, 30, false)]
    public async Task MenuPlan_Overlaps_HandlesBoundariesCorrectly(
        int startYear, int startMonth, int startDay,
        int endYear, int endMonth, int endDay,
        bool expectedOverlap)
    {
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        };

        var overlaps = plan.Overlaps(new DateOnly(startYear, startMonth, startDay), new DateOnly(endYear, endMonth, endDay));

        await Assert.That(overlaps).IsEqualTo(expectedOverlap);
    }

    [Test]
    public async Task OrderIngredients_TryClose_ClosesOnceAndRejectsSecondClose()
    {
        var order = new OrderIngredients { Status = IngredientOrderStatus.Open };

        var firstClose = order.TryClose();
        var secondClose = order.TryClose();

        using (Assert.Multiple())
        {
            await Assert.That(firstClose).IsTrue();
            await Assert.That(order.Status).IsEqualTo(IngredientOrderStatus.Closed);
            await Assert.That(secondClose).IsFalse();
        }
    }

    [Test]
    public async Task Reservation_Cancel_SetsIsActiveToFalseAndAuditMetadata()
    {
        var cancelledAt = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var start = new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);
        var reservation = new Reservation
        {
            IsActive = true,
            ReserveTime = start,
            ReserveEndTime = start.AddHours(2)
        };

        reservation.Cancel("waiter-1", cancelledAt);

        using (Assert.Multiple())
        {
            await Assert.That(reservation.IsActive).IsFalse();
            await Assert.That(reservation.ReserveBlockedUntil).IsEqualTo(start.AddHours(2));
            await Assert.That(reservation.CancelledByUserId).IsEqualTo("waiter-1");
            await Assert.That(reservation.CancelledAt).IsEqualTo(cancelledAt);
        }
    }

    [Test]
    public async Task CatalogAndLookupEntities_SyncNormalizedNameOnNameSet()
    {
        var cat = new Category { Name = "  Салати  " };
        var dishUnit = new DishUnit { Name = " ГРАМ " };
        var ingUnit = new IngredientUnit { Name = " КілоГрам " };
        var dish = new Dish { Name = "  Борщ Український " };
        var ing = new Ingredient { Name = "  Буряк Свіжий " };

        using (Assert.Multiple())
        {
            await Assert.That(cat.NormalizedName).IsEqualTo("салати");
            await Assert.That(dishUnit.NormalizedName).IsEqualTo("грам");
            await Assert.That(ingUnit.NormalizedName).IsEqualTo("кілограм");
            await Assert.That(dish.NormalizedName).IsEqualTo("борщ український");
            await Assert.That(ing.NormalizedName).IsEqualTo("буряк свіжий");
        }
    }

    [Test]
    public async Task Order_TryReassignWaiter_AllowsOpenAndRejectsClosedOrBlank()
    {
        var openOrder = new Order { Status = CustomerOrderStatus.Open, UserId = "w1" };
        var closedOrder = new Order { Status = CustomerOrderStatus.Closed, UserId = "w1" };

        var ok = openOrder.TryReassignWaiter("w2");
        var blankFail = openOrder.TryReassignWaiter("  ");
        var closedFail = closedOrder.TryReassignWaiter("w2");

        using (Assert.Multiple())
        {
            await Assert.That(ok).IsTrue();
            await Assert.That(openOrder.UserId).IsEqualTo("w2");
            await Assert.That(blankFail).IsFalse();
            await Assert.That(closedFail).IsFalse();
            await Assert.That(closedOrder.UserId).IsEqualTo("w1");
        }
    }

    [Test]
    public async Task OrderIngredients_TryCancel_And_Ingredient_UpdateStock_EnforceInvariants()
    {
        var order = new OrderIngredients { Status = IngredientOrderStatus.Open };
        var cancelled = order.TryCancel();
        var secondCancel = order.TryCancel();
        var closeAfterCancel = order.TryClose();

        var ingredient = new Ingredient { Count = 1m, DeliveryDate = new DateOnly(2026, 11, 1) };
        var newDate = new DateOnly(2026, 12, 1);
        ingredient.UpdateStock(5.125m, newDate);

        using (Assert.Multiple())
        {
            await Assert.That(cancelled).IsTrue();
            await Assert.That(order.Status).IsEqualTo(IngredientOrderStatus.Cancelled);
            await Assert.That(secondCancel).IsFalse();
            await Assert.That(closeAfterCancel).IsFalse();
            await Assert.That(ingredient.Count).IsEqualTo(5.125m);
            await Assert.That(ingredient.DeliveryDate).IsEqualTo(newDate);
        }

        await Assert.That(() => ingredient.UpdateStock(-0.001m, newDate)).Throws<ArgumentOutOfRangeException>();
    }
}
