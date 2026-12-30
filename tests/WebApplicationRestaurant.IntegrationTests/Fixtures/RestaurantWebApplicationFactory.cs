using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using TUnit.Core.Interfaces;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.Infrastructure.Seeding;

namespace WebApplicationRestaurant.IntegrationTests.Fixtures;

public sealed partial class RestaurantWebApplicationFactory : WebApplicationFactory<Program>, IAsyncInitializer
{
    private readonly SqliteConnection? _sqliteConnection;
    private readonly string? _postgresConnectionString;
    private bool _initialized;

    public bool IsPostgreSql => !string.IsNullOrWhiteSpace(_postgresConnectionString);

    public RestaurantWebApplicationFactory()
    {
        var basePostgresConnection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (!string.IsNullOrWhiteSpace(basePostgresConnection))
        {
            var builder = new NpgsqlConnectionStringBuilder(basePostgresConnection)
            {
                Database = $"dbrestaurant_test_{Guid.NewGuid():N}"
            };
            _postgresConnectionString = builder.ConnectionString;
        }
        else
        {
            _sqliteConnection = new SqliteConnection("Data Source=:memory:");
            _sqliteConnection.Open();
            _sqliteConnection.CreateFunction("lower", (string? value) => value?.ToLowerInvariant());
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
        if (IsPostgreSql)
        {
            await db.Database.MigrateAsync();
        }
        else
        {
            await db.Database.EnsureCreatedAsync();
        }

        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.InitializeAsync(applyMigrations: false);
        _initialized = true;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        var redisConnection = Environment.GetEnvironmentVariable("TEST_REDIS_CONNECTION") ?? string.Empty;
        var instanceName = $"WebRestaurantTest:{Guid.NewGuid():N}:";
        var allowInMemoryFallback = string.IsNullOrWhiteSpace(redisConnection) ? "true" : "false";

        builder.UseSetting("ConnectionStrings:Redis", redisConnection);
        builder.UseSetting("Cache:InstanceName", instanceName);
        builder.UseSetting("Cache:AllowInMemoryFallback", allowInMemoryFallback);
        builder.UseSetting("DataProtection:AllowUnencryptedKeys", "true");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AllowedHosts"] = "*",
                ["Seeding:RunOnStartup"] = "false",
                ["Seeding:ApplyMigrationsOnStartup"] = "false",
                ["Seeding:SeedDemoUsers"] = "true",
                ["DataProtection:AllowUnencryptedKeys"] = "true",
                ["ConnectionStrings:Redis"] = redisConnection,
                ["Cache:InstanceName"] = instanceName,
                ["Cache:AllowInMemoryFallback"] = allowInMemoryFallback,
                ["RateLimiting:LoginPermitLimit"] = "100",
                ["RateLimiting:LoginWindowSeconds"] = "60"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationContext>>();
            services.RemoveAll<ApplicationContext>();

            if (IsPostgreSql)
            {
                services.AddDbContext<ApplicationContext>(options =>
                    options.UseNpgsql(_postgresConnectionString, npgsql =>
                        {
                            npgsql.MigrationsAssembly(typeof(ApplicationContext).Assembly.GetName().Name);
                            npgsql.EnableRetryOnFailure(
                                maxRetryCount: 3,
                                maxRetryDelay: TimeSpan.FromSeconds(5),
                                errorCodesToAdd: null);
                        })
                        .UseSnakeCaseNamingConvention());
            }
            else
            {
                services.AddDbContext<ApplicationContext>(options =>
                    options.UseSqlite(_sqliteConnection!)
                        .UseSnakeCaseNamingConvention());
            }
        });
    }

    public HttpClient CreateNoRedirectClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost")
        });

    public async Task<HttpClient> CreateAuthenticatedClientAsync(string userName, string password)
    {
        var client = CreateNoRedirectClient();
        var loginPage = await client.GetAsync("/Account/Login");
        loginPage.EnsureSuccessStatusCode();

        var html = await loginPage.Content.ReadAsStringAsync();
        var token = ExtractAntiForgeryToken(html);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["UserName"] = userName,
            ["Password"] = password,
            ["RememberMe"] = "false"
        });

        var loginResponse = await client.PostAsync("/Account/Login", form);
        if (loginResponse.StatusCode != HttpStatusCode.Redirect)
        {
            var body = await loginResponse.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"Login failed for '{userName}' with status {(int)loginResponse.StatusCode}: {body}");
        }

        return client;
    }

    public static string ExtractAntiForgeryToken(string html)
    {
        var match = AntiForgeryTokenRegex().Match(html);
        if (!match.Success)
        {
            throw new InvalidOperationException("Anti-forgery token was not found in HTML response.");
        }

        return match.Groups["token"].Value;
    }

    public override async ValueTask DisposeAsync()
    {
        if (IsPostgreSql && _initialized)
        {
            try
            {
                NpgsqlConnection.ClearAllPools();
                await using var scope = Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
                await db.Database.EnsureDeletedAsync();
                NpgsqlConnection.ClearAllPools();
            }
            catch
            {
                // Ignore cleanup failure on teardown.
            }
        }

        await base.DisposeAsync();
        if (_sqliteConnection is not null)
        {
            await _sqliteConnection.DisposeAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _sqliteConnection?.Dispose();
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"(?<token>[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex AntiForgeryTokenRegex();
}
