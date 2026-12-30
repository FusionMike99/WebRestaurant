using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure.Data;

namespace WebApplicationRestaurant.Infrastructure.Seeding;

public sealed class DatabaseInitializer(
    ApplicationContext context,
    UserManager<User> userManager,
    RoleManager<IdentityRole> roleManager,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<DatabaseInitializer> logger)
{
    private const long AdvisoryLockId = 84729104;

    public async Task InitializeAsync(bool applyMigrations = false, CancellationToken cancellationToken = default)
    {
        var isNpgsql = context.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        var connectionOpened = false;
        var lockAcquired = false;

        try
        {
            if (isNpgsql)
            {
                await context.Database.OpenConnectionAsync(cancellationToken);
                connectionOpened = true;
                await context.Database.ExecuteSqlAsync($"SET lock_timeout = '30s';", cancellationToken);
                await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock({AdvisoryLockId});", cancellationToken);
                lockAcquired = true;
            }

            if (applyMigrations && context.Database.IsRelational())
            {
                await context.Database.MigrateAsync(cancellationToken);
            }

            await SeedReferenceDataAsync(cancellationToken);
            await SeedRolesAsync();

            var seedDemoUsers = configuration.GetValue<bool?>("Seeding:SeedDemoUsers")
                ?? environment.IsDevelopment();

            if (seedDemoUsers)
            {
                await SeedDemoUsersAsync();
            }
            else
            {
                await SeedBootstrapAdminFromConfigAsync();
            }

            logger.DatabaseSeedCompleted();
        }
        finally
        {
            if (connectionOpened)
            {
                try
                {
                    if (lockAcquired)
                    {
                        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({AdvisoryLockId});", CancellationToken.None);
                    }

                    await context.Database.ExecuteSqlAsync($"SET lock_timeout = DEFAULT;", CancellationToken.None);
                }
                catch
                {
                    // Ignore cleanup failures if connection was dropped.
                }
                finally
                {
                    await context.Database.CloseConnectionAsync();
                }
            }
        }
    }

    private async Task SeedReferenceDataAsync(CancellationToken cancellationToken)
    {
        if (!await context.Categories.AnyAsync(cancellationToken))
        {
            context.Categories.AddRange(
                new Category { Name = "Перші страви" },
                new Category { Name = "Другі страви" },
                new Category { Name = "Салати" },
                new Category { Name = "Піца" },
                new Category { Name = "Напої" });
        }

        if (!await context.DishUnits.AnyAsync(cancellationToken))
        {
            context.DishUnits.AddRange(
                new DishUnit { Name = "грам" },
                new DishUnit { Name = "кілограм" },
                new DishUnit { Name = "літр" },
                new DishUnit { Name = "порція" });
        }

        if (!await context.IngredientUnits.AnyAsync(cancellationToken))
        {
            context.IngredientUnits.AddRange(
                new IngredientUnit { Name = "грам" },
                new IngredientUnit { Name = "кілограм" },
                new IngredientUnit { Name = "літр" },
                new IngredientUnit { Name = "штука" });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedRolesAsync()
    {
        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(new IdentityRole(role));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to seed role '{role}': {string.Join("; ", result.Errors.Select(e => e.Description))}");
                }
            }
        }
    }

    private async Task SeedDemoUsersAsync()
    {
        (string UserName, string Email, string Password, string Role, string Name, string Surname)[] demoUsers =
        [
            ("adminIS1", "adminIS1@restaurant.local", "Admin123", AppRoles.AdminIS, "Адміністратор", "ІС"),
            ("adminRes1", "adminRes1@restaurant.local", "Admin123", AppRoles.AdminRes, "Адміністратор", "Ресторану"),
            ("waiter1", "waiter1@restaurant.local", "Waiter123", AppRoles.Waiter, "Олександр", "Офіціант"),
            ("cooker1", "cooker1@restaurant.local", "Cooker123", AppRoles.Cooker, "Максим", "Кухар")
        ];

        foreach (var (userName, email, password, role, name, surname) in demoUsers)
        {
            await EnsureUserWithRoleAsync(userName, email, password, role, name, surname);
        }
    }

    private async Task SeedBootstrapAdminFromConfigAsync()
    {
        var userName = configuration["BootstrapAdmin:UserName"];
        var password = configuration["BootstrapAdmin:Password"];
        var email = configuration["BootstrapAdmin:Email"];

        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var adminRole = await roleManager.FindByNameAsync(AppRoles.AdminIS);
        if (adminRole is not null && await context.UserRoles.AsNoTracking().AnyAsync(ur => ur.RoleId == adminRole.Id))
        {
            return;
        }

        await EnsureUserWithRoleAsync(
            userName,
            string.IsNullOrWhiteSpace(email) ? $"{userName}@restaurant.local" : email,
            password,
            AppRoles.AdminIS,
            configuration["BootstrapAdmin:Name"] ?? "Адміністратор",
            configuration["BootstrapAdmin:Surname"] ?? "Системи");
    }

    private async Task EnsureUserWithRoleAsync(
        string userName,
        string email,
        string password,
        string role,
        string name,
        string surname)
    {
        var existing = await userManager.FindByNameAsync(userName);
        if (existing is not null)
        {
            if (!await userManager.IsInRoleAsync(existing, role))
            {
                var ensureRoleResult = await userManager.AddToRoleAsync(existing, role);
                if (!ensureRoleResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to restore role '{role}' for user '{userName}': {string.Join("; ", ensureRoleResult.Errors.Select(e => e.Description))}");
                }
            }

            return;
        }

        var user = new User
        {
            UserName = userName,
            Email = email,
            Name = name,
            Surname = surname,
            EmailConfirmed = true
        };

        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to seed user '{userName}': {string.Join("; ", createResult.Errors.Select(e => e.Description))}");
        }

        var roleResult = await userManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to assign role '{role}' to user '{userName}': {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
        }
    }
}
