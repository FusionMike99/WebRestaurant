using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.Infrastructure.Identity;

namespace WebApplicationRestaurant.UnitTests.TestInfrastructure;

public sealed class IdentityTestFixture : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    public ApplicationContext Context { get; }
    public UserManager<User> UserManager { get; }
    public RoleManager<IdentityRole> RoleManager { get; }
    public IServiceProvider ScopeServices => _scope.ServiceProvider;

    public IdentityTestFixture()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _connection.CreateFunction("lower", (string? value) => value?.ToLowerInvariant());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddDbContext<ApplicationContext>(options =>
            options.UseSqlite(_connection)
                .UseSnakeCaseNamingConvention());

        services.AddIdentityCore<User>(options =>
        {
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = false;

            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);

            options.User.RequireUniqueEmail = true;
        })
        .AddRoles<IdentityRole>()
        .AddEntityFrameworkStores<ApplicationContext>()
        .AddDefaultTokenProviders();

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();

        Context = _scope.ServiceProvider.GetRequiredService<ApplicationContext>();
        Context.Database.EnsureCreated();

        UserManager = _scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        RoleManager = _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    }

    public TimeProvider TimeProvider { get; } = new FixedIdentityTimeProvider(
        new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));

    public IRestaurantClock Clock => new RestaurantClock(TimeProvider, "UTC");

    public UserManagementService CreateService(
        UserManager<User>? userManagerOverride = null,
        RoleManager<IdentityRole>? roleManagerOverride = null,
        Microsoft.Extensions.Logging.ILogger<UserManagementService>? loggerOverride = null) =>
        new(
            Context,
            userManagerOverride ?? UserManager,
            roleManagerOverride ?? RoleManager,
            TimeProvider,
            Clock,
            loggerOverride ?? NullLogger<UserManagementService>.Instance);

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private sealed class FixedIdentityTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
