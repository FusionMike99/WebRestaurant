using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using Xunit;

namespace WebApplicationRestaurant.UnitTests.Domain;

public sealed class DomainEntitiesTests
{
    [Fact]
    public void Order_RecalculateAmount_SumsUnitPriceTimesCountWithDecimalPrecision()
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

        Assert.Equal(400.97m, order.Amount);
    }

    [Fact]
    public void Order_TryClose_RejectsWhenUnreadyItemsExist()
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

        var closed = order.TryClose(DateTimeOffset.UtcNow);

        Assert.False(closed);
        Assert.Equal(1, order.CountUnreadyItems());
        Assert.Equal(CustomerOrderStatus.Open, order.Status);
        Assert.Null(order.FinishTime);
    }

    [Fact]
    public void Order_TryClose_SucceedsWhenAllReadyAndRejectsSecondClose()
    {
        var closedAt = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        var order = new Order
        {
            Status = CustomerOrderStatus.Open,
            Items =
            [
                new OrderItem { DishId = 1, Status = DishPreparationStatus.Ready }
            ]
        };

        Assert.True(order.TryClose(closedAt));
        Assert.Equal(CustomerOrderStatus.Closed, order.Status);
        Assert.Equal(closedAt, order.FinishTime);

        Assert.False(order.TryClose(closedAt.AddMinutes(5)));
        Assert.Equal(closedAt, order.FinishTime);
    }

    [Theory]
    [InlineData(DishPreparationStatus.Awaiting, DishPreparationStatus.Accepted, true)]
    [InlineData(DishPreparationStatus.Accepted, DishPreparationStatus.Ready, true)]
    [InlineData(DishPreparationStatus.Awaiting, DishPreparationStatus.Ready, false)]
    [InlineData(DishPreparationStatus.Ready, DishPreparationStatus.Accepted, false)]
    [InlineData(DishPreparationStatus.Ready, DishPreparationStatus.Awaiting, false)]
    [InlineData(DishPreparationStatus.Accepted, DishPreparationStatus.Awaiting, false)]
    public void DishPreparationStatusTransitions_EnforcesStateMachine(
        DishPreparationStatus from,
        DishPreparationStatus to,
        bool expected)
    {
        Assert.Equal(expected, DishPreparationStatusTransitions.CanTransition(from, to));
    }

    [Fact]
    public void OrderItem_TryTransitionStatus_AssignsCookerAndRejectsBlankCooker()
    {
        var item = new OrderItem { Status = DishPreparationStatus.Awaiting };

        Assert.False(item.TryTransitionStatus(DishPreparationStatus.Accepted, "   "));
        Assert.Equal(DishPreparationStatus.Awaiting, item.Status);
        Assert.Null(item.CookerUserId);

        Assert.True(item.TryTransitionStatus(DishPreparationStatus.Accepted, "cook-1"));
        Assert.Equal(DishPreparationStatus.Accepted, item.Status);
        Assert.Equal("cook-1", item.CookerUserId);

        Assert.True(item.TryTransitionStatus(DishPreparationStatus.Ready, "cook-2"));
        Assert.Equal(DishPreparationStatus.Ready, item.Status);
        Assert.Equal("cook-2", item.CookerUserId);

        Assert.Null(DishPreparationStatusTransitions.NextStatus(item.Status));
    }

    [Fact]
    public void Ingredient_Replenish_AddsQuantityAndUpdatesDeliveryDate()
    {
        var ingredient = new Ingredient
        {
            Count = 2.5m,
            DeliveryDate = new DateOnly(2026, 11, 1)
        };
        var newDate = new DateOnly(2026, 11, 30);

        ingredient.Replenish(3.75m, newDate);

        Assert.Equal(6.25m, ingredient.Count);
        Assert.Equal(newDate, ingredient.DeliveryDate);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1.5)]
    public void Ingredient_Replenish_ThrowsOnNonPositiveQuantity(decimal invalidQty)
    {
        var ingredient = new Ingredient { Count = 5m };

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ingredient.Replenish(invalidQty, new DateOnly(2026, 11, 30)));
    }

    [Fact]
    public void MenuPlan_DateRangeAndOverlapBoundaries_BehaveCorrectly()
    {
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        };

        Assert.True(plan.HasValidDateRange());
        Assert.True(plan.Overlaps(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 10)));
        Assert.True(plan.Overlaps(new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 1)));
        Assert.False(plan.Overlaps(new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 14)));
        Assert.False(plan.Overlaps(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 30)));

        var invalidPlan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 10),
            PlanEndDate = new DateOnly(2026, 12, 5)
        };
        Assert.False(invalidPlan.HasValidDateRange());
    }

    [Fact]
    public void OrderIngredients_TryClose_And_Reservation_Cancel_WorkAsExpected()
    {
        var order = new OrderIngredients { Status = IngredientOrderStatus.Open };
        Assert.True(order.TryClose());
        Assert.Equal(IngredientOrderStatus.Closed, order.Status);
        Assert.False(order.TryClose());

        var reservation = new Reservation { IsActive = true };
        reservation.Cancel();
        Assert.False(reservation.IsActive);
    }
}
