namespace WebApplicationRestaurant.Domain.Entities;

public class Dish
{
    private string _name = string.Empty;

    public int Id { get; set; }

    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            NormalizedName = value.Trim().ToLowerInvariant();
        }
    }

    public string NormalizedName { get; private set; } = string.Empty;
    public decimal Weight { get; set; }
    public decimal Cost { get; set; }
    public int CategoryId { get; set; }
    public int DishUnitId { get; set; }
    public bool IsArchived { get; set; }
    public int Revision { get; private set; }
    public uint Version { get; set; }

    public Category Category { get; set; } = null!;
    public DishUnit DishUnit { get; set; } = null!;
    public List<RecipeItem> RecipeItems { get; set; } = [];
    public List<OrderItem> OrderItems { get; set; } = [];
    public List<MenuPlan> MenuPlans { get; set; } = [];

    public void IncrementRevision() => Revision++;
}

public class Ingredient
{
    public const decimal MaxStockCount = 999_999_999.999m;

    private string _name = string.Empty;

    public int Id { get; set; }

    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            NormalizedName = value.Trim().ToLowerInvariant();
        }
    }

    public string NormalizedName { get; private set; } = string.Empty;
    public decimal Count { get; set; }
    public DateOnly DeliveryDate { get; set; }
    public int IngredientUnitId { get; set; }
    public bool IsArchived { get; set; }
    public uint Version { get; set; }

    public IngredientUnit IngredientUnit { get; set; } = null!;
    public List<RecipeItem> RecipeItems { get; set; } = [];
    public List<OrderIngredientsItem> OrderIngredientsItems { get; set; } = [];

    public void UpdateStock(decimal count, DateOnly deliveryDate)
    {
        if (count < 0 || count > MaxStockCount)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Ingredient stock must be between 0 and maximum supported capacity.");
        }

        Count = count;
        DeliveryDate = deliveryDate;
    }

    public void Replenish(decimal quantity, DateOnly deliveryDate)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Replenishment quantity must be positive.");
        }

        if (Count > MaxStockCount - quantity)
        {
            throw new InvalidOperationException("Ingredient stock exceeds maximum supported capacity.");
        }

        Count += quantity;
        DeliveryDate = deliveryDate;
    }

    public void Consume(decimal quantity)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Consumption quantity must be positive.");
        }

        if (Count < quantity)
        {
            throw new InvalidOperationException("Insufficient ingredient stock.");
        }

        Count -= quantity;
    }
}

public class RecipeItem
{
    public int DishId { get; set; }
    public int IngredientId { get; set; }
    public decimal Quantity { get; set; } = 1m;

    public Dish Dish { get; set; } = null!;
    public Ingredient Ingredient { get; set; } = null!;
}
