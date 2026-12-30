namespace WebApplicationRestaurant.Domain.Entities;

public interface ILookupEntity
{
    int Id { get; set; }
    string Name { get; set; }
    string NormalizedName { get; }
    bool IsArchived { get; set; }
    uint Version { get; set; }
}

public class Category : ILookupEntity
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
    public bool IsArchived { get; set; }
    public uint Version { get; set; }
    public List<Dish> Dishes { get; set; } = [];
}

public class DishUnit : ILookupEntity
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
    public bool IsArchived { get; set; }
    public uint Version { get; set; }
    public List<Dish> Dishes { get; set; } = [];
}

public class IngredientUnit : ILookupEntity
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
    public bool IsArchived { get; set; }
    public uint Version { get; set; }
    public List<Ingredient> Ingredients { get; set; } = [];
}
