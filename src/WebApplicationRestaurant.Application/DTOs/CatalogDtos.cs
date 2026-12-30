using System.ComponentModel.DataAnnotations;

namespace WebApplicationRestaurant.Application.DTOs;

public sealed record LookupItemDto(int Id, string Name);

public sealed class LookupEditDto
{
    public int Id { get; set; }
    public uint Version { get; set; }

    [Required(ErrorMessage = "Назва є обов'язковою.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Довжина назви має бути від 1 до 100 символів.")]
    [Display(Name = "Назва")]
    public string Name { get; set; } = string.Empty;
}

public sealed record DishListItemDto(
    int Id,
    string Name,
    decimal Weight,
    decimal Cost,
    string CategoryName,
    string DishUnitName);

public sealed record DishRecipeIngredientDto(
    int IngredientId,
    string IngredientName,
    string UnitName,
    decimal Quantity);

public sealed record DishDetailsDto(
    int Id,
    string Name,
    decimal Weight,
    decimal Cost,
    string CategoryName,
    string DishUnitName,
    IReadOnlyList<DishRecipeIngredientDto> RecipeItems);

public sealed class DishEditDto
{
    public int Id { get; set; }
    public uint Version { get; set; }

    [Required(ErrorMessage = "Назва страви є обов'язковою.")]
    [StringLength(150, MinimumLength = 1, ErrorMessage = "Довжина назви має бути від 1 до 150 символів.")]
    [Display(Name = "Назва")]
    public string Name { get; set; } = string.Empty;

    [Range(0.001, 100000, ErrorMessage = "Вага має бути додатною.")]
    [Display(Name = "Вага")]
    public decimal Weight { get; set; }

    [Range(0, 1000000, ErrorMessage = "Вартість не може бути від'ємною.")]
    [Display(Name = "Вартість")]
    public decimal Cost { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Оберіть категорію.")]
    [Display(Name = "Категорія")]
    public int CategoryId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Оберіть одиницю виміру.")]
    [Display(Name = "Одиниця виміру")]
    public int DishUnitId { get; set; }
}

public sealed class RecipeItemInputDto : IValidatableObject
{
    public int IngredientId { get; set; }
    public string IngredientName { get; set; } = string.Empty;
    public string UnitName { get; set; } = string.Empty;
    public bool IsArchivedIngredient { get; set; }
    public bool IsSelected { get; set; }

    [Display(Name = "Кількість")]
    public decimal? Quantity { get; set; } = 1m;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (IsSelected && (!Quantity.HasValue || Quantity.Value < 0.001m || Quantity.Value > 100000m))
        {
            yield return new ValidationResult(
                "Кількість має бути від 0.001 до 100000.",
                [nameof(Quantity)]);
        }
        else if (IsSelected && Quantity.HasValue && decimal.Round(Quantity.Value, 3) != Quantity.Value)
        {
            yield return new ValidationResult(
                "Кількість може містити не більше 3 знаків після коми.",
                [nameof(Quantity)]);
        }
    }
}

public sealed class DishRecipeEditDto
{
    public int DishId { get; set; }
    public uint Version { get; set; }
    public string DishName { get; set; } = string.Empty;
    public List<RecipeItemInputDto> Items { get; set; } = [];
}

public sealed record IngredientListItemDto(
    int Id,
    string Name,
    decimal Count,
    DateOnly DeliveryDate,
    string IngredientUnitName);

public sealed class IngredientEditDto
{
    public int Id { get; set; }
    public uint Version { get; set; }

    [Required(ErrorMessage = "Назва інгредієнта є обов'язковою.")]
    [StringLength(150, MinimumLength = 1, ErrorMessage = "Довжина назви має бути від 1 до 150 символів.")]
    [Display(Name = "Назва")]
    public string Name { get; set; } = string.Empty;

    [Range(0, 1000000, ErrorMessage = "Кількість не може бути від'ємною.")]
    [Display(Name = "Кількість")]
    public decimal Count { get; set; }

    [Required(ErrorMessage = "Дата доставки є обов'язковою.")]
    [Display(Name = "Дата доставки")]
    [DataType(DataType.Date)]
    public DateOnly? DeliveryDate { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Оберіть одиницю виміру.")]
    [Display(Name = "Одиниця виміру")]
    public int IngredientUnitId { get; set; }
}
