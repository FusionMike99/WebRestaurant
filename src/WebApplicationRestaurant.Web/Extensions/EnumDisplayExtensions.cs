using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Web.Extensions;

public static class EnumDisplayExtensions
{
    public static string ToDisplayName(this DishPreparationStatus status) =>
        status switch
        {
            DishPreparationStatus.Awaiting => "Очікує",
            DishPreparationStatus.Accepted => "Прийнято в роботу",
            DishPreparationStatus.Ready => "Готово",
            _ => status.ToString()
        };

    public static string ToBadgeClass(this DishPreparationStatus status) =>
        status switch
        {
            DishPreparationStatus.Awaiting => "bg-secondary",
            DishPreparationStatus.Accepted => "bg-warning text-dark",
            DishPreparationStatus.Ready => "bg-success",
            _ => "bg-light text-dark"
        };

    public static string ToActionLabel(this DishPreparationStatus nextStatus) =>
        nextStatus switch
        {
            DishPreparationStatus.Accepted => "Прийняти страву",
            DishPreparationStatus.Ready => "Страва приготовлена",
            _ => "Оновити статус"
        };

    public static string ToDisplayName(this CustomerOrderStatus status) =>
        status switch
        {
            CustomerOrderStatus.Open => "Відкрито",
            CustomerOrderStatus.Closed => "Закрито",
            CustomerOrderStatus.Cancelled => "Скасовано",
            _ => status.ToString()
        };

    public static string ToBadgeClass(this CustomerOrderStatus status) =>
        status switch
        {
            CustomerOrderStatus.Open => "bg-primary",
            CustomerOrderStatus.Closed => "bg-success",
            CustomerOrderStatus.Cancelled => "bg-danger",
            _ => "bg-secondary"
        };

    public static string ToDisplayName(this IngredientOrderStatus status) =>
        status switch
        {
            IngredientOrderStatus.Open => "Відкрито",
            IngredientOrderStatus.Closed => "Закрито",
            IngredientOrderStatus.Cancelled => "Скасовано",
            _ => status.ToString()
        };

    public static string ToBadgeClass(this IngredientOrderStatus status) =>
        status switch
        {
            IngredientOrderStatus.Open => "bg-primary",
            IngredientOrderStatus.Closed => "bg-success",
            IngredientOrderStatus.Cancelled => "bg-danger",
            _ => "bg-secondary"
        };
}
