using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Infrastructure.Data;

public class ApplicationContext(DbContextOptions<ApplicationContext> options)
    : IdentityDbContext<User>(options), IApplicationDbContext
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Dish> Dishes => Set<Dish>();
    public DbSet<DishUnit> DishUnits => Set<DishUnit>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<IngredientUnit> IngredientUnits => Set<IngredientUnit>();
    public DbSet<RecipeItem> RecipeItems => Set<RecipeItem>();
    public DbSet<MenuPlan> MenuPlans => Set<MenuPlan>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderIngredients> OrderIngredients => Set<OrderIngredients>();
    public DbSet<OrderIngredientsItem> OrderIngredientsItems => Set<OrderIngredientsItem>();
    public DbSet<Place> Places => Set<Place>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<Schedule> Schedules => Set<Schedule>();

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken);
        }

        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await operation(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationContext).Assembly);

        ConfigureConcurrencyTokens(modelBuilder);
        ConfigureProviderSpecificConverters(modelBuilder);
    }

    private void ConfigureConcurrencyTokens(ModelBuilder modelBuilder)
    {
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

        ConfigureVersion<Ingredient>(modelBuilder, isNpgsql);
        ConfigureVersion<Place>(modelBuilder, isNpgsql);
        ConfigureVersion<Reservation>(modelBuilder, isNpgsql);
        ConfigureVersion<Order>(modelBuilder, isNpgsql);
        ConfigureVersion<OrderItem>(modelBuilder, isNpgsql);
        ConfigureVersion<OrderIngredients>(modelBuilder, isNpgsql);
    }

    private static void ConfigureVersion<TEntity>(ModelBuilder modelBuilder, bool isNpgsql)
        where TEntity : class
    {
        var prop = modelBuilder.Entity<TEntity>().Property<uint>("Version");
        if (isNpgsql)
        {
            prop.IsRowVersion();
        }
        else
        {
            prop.IsConcurrencyToken().ValueGeneratedNever().HasDefaultValue(0u);
        }
    }

    private void ConfigureProviderSpecificConverters(ModelBuilder modelBuilder)
    {
        var isSqlite = Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;
        if (!isSqlite)
        {
            return;
        }

        var dtoConverter = new DateTimeOffsetToBinaryConverter();
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetValueConverter(dtoConverter);
                }
            }
        }
    }
}
