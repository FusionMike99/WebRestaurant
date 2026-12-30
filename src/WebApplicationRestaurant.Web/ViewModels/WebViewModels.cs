using System.ComponentModel.DataAnnotations;
using WebApplicationRestaurant.Application.DTOs;

namespace WebApplicationRestaurant.Web.ViewModels;

public sealed class LoginViewModel
{
    [Required(ErrorMessage = "Логін є обов'язковим.")]
    [Display(Name = "Логін")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Пароль є обов'язковим.")]
    [DataType(DataType.Password)]
    [Display(Name = "Пароль")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Запам'ятати?")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public sealed class ErrorViewModel
{
    public string? RequestId { get; set; }
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}

public sealed class HomeIndexViewModel
{
    public bool IsAdminIS { get; init; }
    public bool IsAdminRes { get; init; }
    public bool IsWaiter { get; init; }
    public bool IsCooker { get; init; }
    public IReadOnlyList<PlaceOptionDto> WaiterTodayPlaces { get; init; } = [];
}

public sealed class OrderCheckoutViewModel
{
    public Guid? IdempotencyKey { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Оберіть столик.")]
    [Display(Name = "Столик")]
    public int PlaceId { get; set; }

    public IReadOnlyList<OrderCartItemViewDto> CartItems { get; set; } = [];
    public decimal TotalAmount => CartItems.Sum(i => i.LineTotal);
}

public sealed class IngredientOrderCheckoutViewModel
{
    public Guid? IdempotencyKey { get; set; }

    [Required(ErrorMessage = "Дата замовлення є обов'язковою.")]
    [DataType(DataType.Date)]
    [Display(Name = "Дата замовлення")]
    public DateOnly? OrderDate { get; set; }

    public IReadOnlyList<IngredientCartItemViewDto> CartItems { get; set; } = [];
}

public sealed class PaginationViewModel
{
    public int Page { get; init; }
    public int TotalPages { get; init; }
    public int TotalCount { get; init; }
    public string Action { get; init; } = "Index";
    public int? RouteId { get; init; }
    public string? Status { get; init; }
}
