namespace WebApplicationRestaurant.Domain.Entities;

public interface ILookupEntity
{
    int Id { get; set; }
    string Name { get; set; }
    bool IsArchived { get; set; }
}

public class Category : ILookupEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
    public List<Dish> Dishes { get; set; } = [];
}

public class DishUnit : ILookupEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
    public List<Dish> Dishes { get; set; } = [];
}

public class IngredientUnit : ILookupEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
    public List<Ingredient> Ingredients { get; set; } = [];
}
