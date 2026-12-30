using System.ComponentModel.DataAnnotations;
using WebApplicationRestaurant.Application.Common;

namespace WebApplicationRestaurant.Application.DTOs;

public sealed record MenuPlanListItemDto(
    int Id,
    DateOnly PlanStartDate,
    DateOnly PlanEndDate,
    int DishesCount);

public sealed record MenuPlanDetailsDto(
    int Id,
    DateOnly PlanStartDate,
    DateOnly PlanEndDate,
    IReadOnlyList<DishListItemDto> Dishes);

public sealed class MenuPlanEditDto
{
    public int Id { get; set; }
    public uint Version { get; set; }

    [Required(ErrorMessage = "Дата початку плану є обов'язковою.")]
    [Display(Name = "Дата початку плану")]
    [DataType(DataType.Date)]
    public DateOnly? PlanStartDate { get; set; }

    [Required(ErrorMessage = "Дата закінчення плану є обов'язковою.")]
    [Display(Name = "Дата закінчення плану")]
    [DataType(DataType.Date)]
    public DateOnly? PlanEndDate { get; set; }
}

public sealed class MenuDishesEditDto
{
    public int MenuId { get; set; }
    public uint Version { get; set; }
    public DateOnly PlanStartDate { get; set; }
    public DateOnly PlanEndDate { get; set; }
    public IReadOnlyList<DishListItemDto> AllDishes { get; set; } = [];
    public List<int> SelectedDishIds { get; set; } = [];
}

public sealed record ScheduleListItemDto(
    int Id,
    DateOnly WorkingDate,
    string UserId,
    string WaiterFullName,
    int PlacesCount);

public sealed record ScheduleDetailsDto(
    int Id,
    DateOnly WorkingDate,
    string UserId,
    string WaiterFullName,
    IReadOnlyList<PlaceOptionDto> Places);

public sealed class ScheduleEditDto
{
    public int Id { get; set; }
    public uint Version { get; set; }

    [Required(ErrorMessage = "Дата роботи є обов'язковою.")]
    [Display(Name = "Дата роботи")]
    [DataType(DataType.Date)]
    public DateOnly? WorkingDate { get; set; }

    [Required(ErrorMessage = "Оберіть офіціанта.")]
    [Display(Name = "Офіціант")]
    public string UserId { get; set; } = string.Empty;
}

public sealed record PlaceOptionDto(int Id, int Number);

public sealed class SchedulePlacesEditDto
{
    public int ScheduleId { get; set; }
    public uint Version { get; set; }
    public DateOnly WorkingDate { get; set; }
    public string WaiterFullName { get; set; } = string.Empty;
    public IReadOnlyList<PlaceOptionDto> AllPlaces { get; set; } = [];
    public List<int> SelectedPlaceIds { get; set; } = [];
}

public sealed record ReservationListItemDto(
    int Id,
    int PlaceId,
    int TableNumber,
    string ReserverName,
    DateTimeOffset ReserveTime,
    DateTimeOffset ReserveEndTime,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset ReserveBlockedUntil = default);

public sealed record PlaceListItemDto(
    int Id,
    int Number,
    int ActiveReservationsCount,
    DateTimeOffset? NextReserveTime,
    string? NextReserverName);

public sealed record PlaceDetailsDto(
    int Id,
    int Number,
    int ActiveFutureReservationsCount,
    PagedResult<ReservationListItemDto> Reservations);

public sealed class PlaceEditDto
{
    public int Id { get; set; }
    public uint Version { get; set; }

    [Range(1, 10000, ErrorMessage = "Номер столика має бути додатним.")]
    [Display(Name = "Номер столика")]
    public int Number { get; set; }
}

public sealed class CreateReservationDto
{
    public int PlaceId { get; set; }
    public int TableNumber { get; set; }

    [Required(ErrorMessage = "Ім'я гостя є обов'язковим.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Довжина імені має бути від 1 до 100 символів.")]
    [Display(Name = "Ім'я того, хто забронював")]
    public string ReserverName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Час бронювання є обов'язковим.")]
    [Display(Name = "Час бронювання")]
    public DateTime? ReserveTime { get; set; }
}
