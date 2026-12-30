using System.ComponentModel.DataAnnotations;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Application.DTOs;

public sealed record CartEntryDto(int ItemId, decimal Quantity);

public sealed record OrderCartItemViewDto(
    int DishId,
    string DishName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public sealed record IngredientCartItemViewDto(
    int IngredientId,
    string IngredientName,
    string UnitName,
    decimal Quantity);

public sealed class CreateOrderDto
{
    [Range(1, int.MaxValue, ErrorMessage = "Оберіть столик.")]
    [Display(Name = "Столик")]
    public int PlaceId { get; set; }

    public Guid? IdempotencyKey { get; set; }
}

public sealed record OrderListItemDto(
    int Id,
    DateTimeOffset CreateTime,
    DateTimeOffset? FinishTime,
    decimal Amount,
    CustomerOrderStatus Status,
    int TableNumber,
    string WaiterFullName,
    int ItemsCount);

public sealed record OrderItemDetailsDto(
    int DishId,
    string DishName,
    int Count,
    decimal UnitPrice,
    decimal LineTotal,
    DishPreparationStatus Status,
    string? CookerFullName);

public sealed record OrderDetailsDto(
    int Id,
    DateTimeOffset CreateTime,
    DateTimeOffset? FinishTime,
    decimal Amount,
    CustomerOrderStatus Status,
    int TableNumber,
    string WaiterFullName,
    IReadOnlyList<OrderItemDetailsDto> Items,
    string WaiterUserId = "")
{
    public bool CanCancel =>
        Status == CustomerOrderStatus.Open
        && Items.Count > 0
        && Items.All(i => i.Status == DishPreparationStatus.Awaiting);
}

public sealed record KitchenDishItemDto(
    int OrderId,
    int DishId,
    string DishName,
    int TableNumber,
    int Count,
    DishPreparationStatus Status,
    DishPreparationStatus? NextStatus,
    string? CookerFullName);

public sealed class CreateIngredientOrderDto
{
    [Required(ErrorMessage = "Дата замовлення є обов'язковою.")]
    [DataType(DataType.Date)]
    [Display(Name = "Дата замовлення")]
    public DateOnly? OrderDate { get; set; }

    public Guid? IdempotencyKey { get; set; }
}

public sealed record IngredientOrderListItemDto(
    int Id,
    DateTimeOffset CreateDate,
    DateOnly OrderDate,
    IngredientOrderStatus Status,
    string CookerFullName,
    int ItemsCount);

public sealed record IngredientOrderItemDetailsDto(
    int IngredientId,
    string IngredientName,
    string UnitName,
    decimal Count);

public sealed record IngredientOrderDetailsDto(
    int Id,
    DateTimeOffset CreateDate,
    DateOnly OrderDate,
    IngredientOrderStatus Status,
    string CookerFullName,
    IReadOnlyList<IngredientOrderItemDetailsDto> Items);
