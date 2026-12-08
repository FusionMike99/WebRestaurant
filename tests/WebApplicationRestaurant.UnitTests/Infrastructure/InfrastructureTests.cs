using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.Infrastructure.Seeding;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Infrastructure;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class InfrastructureTests(SqliteTestDb db)
{
    [Test]
    public async Task ExecuteInTransactionAsync_WhenResultFails_RollsBackChangesAndClearsTracker()
    {
        var category = new Category { Name = "Перші страви" };
        db.Context.Categories.Add(category);
        await db.Context.SaveChangesAsync();

        var result = await db.Context.ExecuteInTransactionAsync(async ct =>
        {
            db.Context.Categories.Add(new Category { Name = "Тимчасова" });
            await db.Context.SaveChangesAsync(ct);
            return Result.ValidationError("Помилка валідації.");
        });

        var persistedCount = await db.Context.Categories.AsNoTracking().CountAsync();
        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persistedCount).IsEqualTo(1);
            await Assert.That(db.Context.ChangeTracker.Entries().Any()).IsFalse();
        }
    }

    [Test]
    public async Task DatabaseInitializer_ProductionWithoutSeedDemoUsers_SkipsDemoUsersAndRespectsExistingAdmin()
    {
        await using var fixture = new IdentityTestFixture();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BootstrapAdmin:UserName"] = "root_admin",
                ["BootstrapAdmin:Password"] = "StrongBoot1"
            })
            .Build();

        var env = new StubHostEnvironment(Environments.Production);
        var initializer = new DatabaseInitializer(
            fixture.Context,
            fixture.UserManager,
            fixture.RoleManager,
            config,
            env,
            NullLogger<DatabaseInitializer>.Instance);

        await initializer.InitializeAsync(applyMigrations: false);

        var demoUser = await fixture.UserManager.FindByNameAsync("adminIS1");
        var bootstrapUser = await fixture.UserManager.FindByNameAsync("root_admin");

        // Second run with different BootstrapAdmin config must skip creating another bootstrap user.
        var secondConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BootstrapAdmin:UserName"] = "second_admin",
                ["BootstrapAdmin:Password"] = "StrongBoot2"
            })
            .Build();
        var secondInitializer = new DatabaseInitializer(
            fixture.Context,
            fixture.UserManager,
            fixture.RoleManager,
            secondConfig,
            env,
            NullLogger<DatabaseInitializer>.Instance);

        await secondInitializer.InitializeAsync(applyMigrations: false);
        var secondBootstrap = await fixture.UserManager.FindByNameAsync("second_admin");
        var admins = await fixture.UserManager.GetUsersInRoleAsync(AppRoles.AdminIS);

        using (Assert.Multiple())
        {
            await Assert.That(demoUser).IsNull();
            await Assert.That(bootstrapUser).IsNotNull();
            await Assert.That(secondBootstrap).IsNull();
            await Assert.That(admins.Count).IsEqualTo(1);
        }
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "WebApplicationRestaurant.Web";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; }
            = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
