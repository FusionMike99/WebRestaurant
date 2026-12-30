using Microsoft.AspNetCore.Identity;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Domain.Entities;

public class Order
{
    public int Id { get; set; }
    public DateTimeOffset CreateTime { get; set; }
    public DateTimeOffset? FinishTime { get; private set; }
    public decimal Amount { get; private set; }
    public CustomerOrderStatus Status { get; set; } = CustomerOrderStatus.Open;
    public int PlaceId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public Guid? IdempotencyKey { get; set; }
    public uint Version { get; set; }

    public Place Place { get; set; } = null!;
    public User User { get; set; } = null!;
    public List<OrderItem> Items { get; set; } = [];

    public void RecalculateAmount() =>
        Amount = Items.Sum(item => item.UnitPrice * item.Count);

    public int CountUnreadyItems() =>
        Items.Count(item => item.Status != DishPreparationStatus.Ready);

    public bool TryReassignWaiter(string newWaiterUserId)
    {
        if (Status != CustomerOrderStatus.Open
            || string.IsNullOrWhiteSpace(newWaiterUserId)
            || string.Equals(UserId, newWaiterUserId, StringComparison.Ordinal))
        {
            return false;
        }

        UserId = newWaiterUserId;
        return true;
    }

    public bool TryClose(DateTimeOffset closedAt)
    {
        if (Status != CustomerOrderStatus.Open || Items.Count == 0 || CountUnreadyItems() > 0)
        {
            return false;
        }

        Status = CustomerOrderStatus.Closed;
        FinishTime = closedAt;
        return true;
    }

    public bool CanCancel() =>
        Status == CustomerOrderStatus.Open
        && Items.Count > 0
        && Items.All(item => item.Status == DishPreparationStatus.Awaiting);

    public bool TryCancel(DateTimeOffset cancelledAt)
    {
        if (!CanCancel())
        {
            return false;
        }

        Status = CustomerOrderStatus.Cancelled;
        FinishTime = cancelledAt;
        return true;
    }
}

public class OrderItem
{
    public int OrderId { get; set; }
    public int DishId { get; set; }
    public int Count { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public DishPreparationStatus Status { get; set; } = DishPreparationStatus.Awaiting;
    public string? CookerUserId { get; set; }
    public uint Version { get; set; }

    public Order Order { get; set; } = null!;
    public Dish Dish { get; set; } = null!;
    public User? Cooker { get; set; }

    public bool TryTransitionStatus(DishPreparationStatus nextStatus, string cookerUserId)
    {
        if (string.IsNullOrWhiteSpace(cookerUserId))
        {
            return false;
        }

        if (!DishPreparationStatusTransitions.CanTransition(Status, nextStatus))
        {
            return false;
        }

        if (Status == DishPreparationStatus.Accepted
            && !string.IsNullOrWhiteSpace(CookerUserId)
            && !string.Equals(CookerUserId, cookerUserId, StringComparison.Ordinal))
        {
            return false;
        }

        Status = nextStatus;
        CookerUserId = cookerUserId;
        return true;
    }
}

public class OrderIngredients
{
    public int Id { get; set; }
    public DateTimeOffset CreateDate { get; set; }
    public DateOnly OrderDate { get; set; }
    public IngredientOrderStatus Status { get; set; } = IngredientOrderStatus.Open;
    public string UserId { get; set; } = string.Empty;
    public Guid? IdempotencyKey { get; set; }
    public uint Version { get; set; }

    public User User { get; set; } = null!;
    public List<OrderIngredientsItem> Items { get; set; } = [];

    public bool TryClose()
    {
        if (Status != IngredientOrderStatus.Open)
        {
            return false;
        }

        Status = IngredientOrderStatus.Closed;
        return true;
    }

    public bool TryCancel()
    {
        if (Status != IngredientOrderStatus.Open)
        {
            return false;
        }

        Status = IngredientOrderStatus.Cancelled;
        return true;
    }
}

public class OrderIngredientsItem
{
    public int IngredientId { get; set; }
    public int OrderIngredientsId { get; set; }
    public decimal Count { get; set; } = 1m;

    public Ingredient Ingredient { get; set; } = null!;
    public OrderIngredients OrderIngredients { get; set; } = null!;
}

public class User : IdentityUser
{
    public string Name { get; set; } = string.Empty;
    public string Surname { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public List<Order> Orders { get; set; } = [];
    public List<OrderIngredients> OrderIngredients { get; set; } = [];
    public List<OrderItem> PreparedOrderItems { get; set; } = [];
    public List<Schedule> Schedules { get; set; } = [];
    public List<Reservation> CreatedReservations { get; set; } = [];
    public List<Reservation> CancelledReservations { get; set; } = [];
}
