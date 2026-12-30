using System.Data.Common;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Infrastructure.Data;

public class ApplicationContext(DbContextOptions<ApplicationContext> options)
    : IdentityDbContext<User>(options), IApplicationDbContext, IDataProtectionKeyContext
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
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken);
        }

        var strategy = Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            ChangeTracker.Clear();
            await using var transaction = await Database.BeginTransactionAsync(ct);
            try
            {
                var result = await operation(ct);
                if (result is Result { IsSuccess: false })
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    ChangeTracker.Clear();
                }
                else
                {
                    await transaction.CommitAsync(ct);
                }

                return result;
            }
            catch
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch
                {
                    // Preserve original exception when connection is already broken.
                }

                ChangeTracker.Clear();
                throw;
            }
        }, cancellationToken);
    }

    public void SetOriginalVersion<TEntity>(TEntity entity, uint version) where TEntity : class =>
        Entry(entity).Property<uint>("Version").OriginalValue = version;

    public bool IsUniqueOrExclusionViolation(DbUpdateException exception)
    {
        if (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation
            })
        {
            return true;
        }

        if (exception.InnerException is DbException dbException
            && string.Equals(dbException.GetType().Name, "SqliteException", StringComparison.Ordinal)
            && dbException.GetType().GetProperty("SqliteExtendedErrorCode")?.GetValue(dbException) is 1555 or 2067)
        {
            return true;
        }

        return false;
    }

    public bool IsForeignKeyViolation(DbUpdateException exception)
    {
        if (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.ForeignKeyViolation
            })
        {
            return true;
        }

        if (exception.InnerException is DbException dbException
            && string.Equals(dbException.GetType().Name, "SqliteException", StringComparison.Ordinal)
            && dbException.GetType().GetProperty("SqliteExtendedErrorCode")?.GetValue(dbException) is 787)
        {
            return true;
        }

        return false;
    }

    public Task LockOrderRowAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (!isNpgsql || Database.CurrentTransaction is null)
        {
            return Task.CompletedTask;
        }

        return Database.ExecuteSqlAsync(
            $"SELECT 1 FROM orders WHERE id = {orderId} FOR UPDATE",
            cancellationToken);
    }

    public Task LockIngredientOrderRowAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (!isNpgsql || Database.CurrentTransaction is null)
        {
            return Task.CompletedTask;
        }

        return Database.ExecuteSqlAsync(
            $"SELECT 1 FROM order_ingredients WHERE id = {orderId} FOR UPDATE",
            cancellationToken);
    }

    public Task LockIngredientsAsync(IReadOnlyCollection<int> ingredientIds, CancellationToken cancellationToken = default)
    {
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (!isNpgsql || Database.CurrentTransaction is null || ingredientIds.Count == 0)
        {
            return Task.CompletedTask;
        }

        var sortedIds = ingredientIds.Distinct().OrderBy(id => id).ToArray();
        return Database.ExecuteSqlAsync(
            $"SELECT 1 FROM ingredients WHERE id = ANY({sortedIds}) ORDER BY id FOR UPDATE",
            cancellationToken);
    }

    public Task LockRoleRowAsync(string normalizedRoleName, CancellationToken cancellationToken = default)
    {
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (!isNpgsql || Database.CurrentTransaction is null)
        {
            return Task.CompletedTask;
        }

        return Database.ExecuteSqlAsync(
            $"SELECT 1 FROM asp_net_roles WHERE normalized_name = {normalizedRoleName} FOR UPDATE",
            cancellationToken);
    }

    public void ClearChangeTracker() => ChangeTracker.Clear();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (isNpgsql)
        {
            modelBuilder.HasPostgresExtension("btree_gist");
        }

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationContext).Assembly);

        ConfigureConcurrencyTokens(modelBuilder, isNpgsql);
        ConfigureProviderSpecificConverters(modelBuilder);
    }

    private static void ConfigureConcurrencyTokens(ModelBuilder modelBuilder, bool isNpgsql)
    {
        ConfigureVersion<Category>(modelBuilder, isNpgsql);
        ConfigureVersion<DishUnit>(modelBuilder, isNpgsql);
        ConfigureVersion<IngredientUnit>(modelBuilder, isNpgsql);
        ConfigureVersion<Dish>(modelBuilder, isNpgsql);
        ConfigureVersion<Ingredient>(modelBuilder, isNpgsql);
        ConfigureVersion<MenuPlan>(modelBuilder, isNpgsql);
        ConfigureVersion<Schedule>(modelBuilder, isNpgsql);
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
