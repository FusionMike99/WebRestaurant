namespace WebApplicationRestaurant.Domain.Enums;

public enum DishPreparationStatus
{
    Awaiting = 1,
    Accepted = 2,
    Ready = 3
}

public static class DishPreparationStatusTransitions
{
    public static bool CanTransition(DishPreparationStatus from, DishPreparationStatus to) =>
        (from, to) switch
        {
            (DishPreparationStatus.Awaiting, DishPreparationStatus.Accepted) => true,
            (DishPreparationStatus.Accepted, DishPreparationStatus.Ready) => true,
            _ => false
        };

    public static DishPreparationStatus? NextStatus(DishPreparationStatus current) =>
        current switch
        {
            DishPreparationStatus.Awaiting => DishPreparationStatus.Accepted,
            DishPreparationStatus.Accepted => DishPreparationStatus.Ready,
            _ => null
        };
}

public enum CustomerOrderStatus
{
    Open = 1,
    Closed = 2,
    Cancelled = 3
}

public enum IngredientOrderStatus
{
    Open = 1,
    Closed = 2,
    Cancelled = 3
}
