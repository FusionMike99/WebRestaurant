using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.IntegrationTests.Fixtures;

namespace WebApplicationRestaurant.IntegrationTests;

[ClassDataSource<RestaurantWebApplicationFactory>(Shared = SharedType.PerClass)]
[NotInParallel]
public sealed class SecurityAndHealthIntegrationTests(RestaurantWebApplicationFactory factory)
{
    [Test]
    [Arguments("/")]
    [Arguments("/Administration/Users")]
    [Arguments("/Administration/Roles")]
    [Arguments("/Administration/Categories")]
    [Arguments("/Administration/Dishes")]
    [Arguments("/Administration/Ingredients")]
    [Arguments("/Administration/ChangingOrderIngredientsStatuses")]
    [Arguments("/RestaurantAdministration/MenuPlans")]
    [Arguments("/RestaurantAdministration/Schedules")]
    [Arguments("/RestaurantAdministration/Places")]
    [Arguments("/Waiter/BookingTables")]
    [Arguments("/Waiter/Ordering")]
    [Arguments("/Waiter/ChangingOrderStatuses")]
    [Arguments("/Cooker/ChangingDishStatuses")]
    [Arguments("/Cooker/OrderingIngredients")]
    public async Task AnonymousRequests_ToProtectedEndpoints_RedirectToLogin(string url)
    {
        using var client = factory.CreateNoRedirectClient();

        var response = await client.GetAsync(url);

        using (Assert.Multiple())
        {
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
            await Assert.That(response.Headers.Location?.ToString())
                .Contains("/Account/Login", StringComparison.OrdinalIgnoreCase);
        }
    }

    [Test]
    [Arguments("waiter1", "Waiter123", "/Administration/Users")]
    [Arguments("waiter1", "Waiter123", "/RestaurantAdministration/MenuPlans")]
    [Arguments("waiter1", "Waiter123", "/RestaurantAdministration/Places")]
    [Arguments("waiter1", "Waiter123", "/Cooker/ChangingDishStatuses")]
    [Arguments("cooker1", "Cooker123", "/Administration/Categories")]
    [Arguments("cooker1", "Cooker123", "/Waiter/Ordering")]
    [Arguments("adminRes1", "Admin123", "/Administration/Users")]
    [Arguments("adminIS1", "Admin123", "/RestaurantAdministration/Schedules")]
    public async Task CrossRoleAccess_IsDenied(string userName, string password, string forbiddenUrl)
    {
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        var response = await client.GetAsync(forbiddenUrl);

        var isDenied = response.StatusCode == HttpStatusCode.Forbidden
            || (response.StatusCode == HttpStatusCode.Redirect
                && response.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true);

        await Assert.That(isDenied)
            .IsTrue()
            .Because($"Expected Forbidden or redirect to AccessDenied, got {(int)response.StatusCode} ({response.Headers.Location}).");
    }

    [Test]
    [Arguments("adminIS1", "Admin123", "/Administration/Users")]
    [Arguments("adminIS1", "Admin123", "/Administration/Categories")]
    [Arguments("adminIS1", "Admin123", "/Administration/Dishes")]
    [Arguments("adminIS1", "Admin123", "/Administration/Roles")]
    [Arguments("adminRes1", "Admin123", "/RestaurantAdministration/MenuPlans")]
    [Arguments("adminRes1", "Admin123", "/RestaurantAdministration/Schedules")]
    [Arguments("adminRes1", "Admin123", "/RestaurantAdministration/Places")]
    [Arguments("waiter1", "Waiter123", "/Waiter/BookingTables")]
    [Arguments("waiter1", "Waiter123", "/Waiter/Ordering")]
    [Arguments("waiter1", "Waiter123", "/Waiter/ChangingOrderStatuses")]
    [Arguments("cooker1", "Cooker123", "/Cooker/ChangingDishStatuses")]
    [Arguments("cooker1", "Cooker123", "/Cooker/OrderingIngredients")]
    public async Task AuthorizedRoleAccess_ReturnsOk(string userName, string password, string allowedUrl)
    {
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        var response = await client.GetAsync(allowedUrl);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    [Arguments("adminIS1", "Admin123", "/Account/Logout")]
    [Arguments("adminIS1", "Admin123", "/Administration/Categories/Create")]
    [Arguments("waiter1", "Waiter123", "/Waiter/Ordering/AddToCart")]
    [Arguments("cooker1", "Cooker123", "/Cooker/ChangingDishStatuses/ChangeStatus")]
    public async Task PostWithoutAntiForgeryToken_ReturnsBadRequest(string userName, string password, string url)
    {
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Name"] = "Test" });
        var response = await client.PostAsync(url, content);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    [Test]
    [Arguments("adminIS1", "Admin123", "/Account/Logout")]
    [Arguments("adminIS1", "Admin123", "/Administration/ChangingOrderIngredientsStatuses/CloseOrder/1")]
    [Arguments("waiter1", "Waiter123", "/Waiter/Ordering/ClearCart")]
    [Arguments("cooker1", "Cooker123", "/Cooker/ChangingDishStatuses/ChangeStatus")]
    public async Task GetRequests_ToStateChangingActions_AreRejected(string userName, string password, string url)
    {
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        var response = await client.GetAsync(url);

        await Assert.That(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
            .IsTrue()
            .Because($"Expected 404 or 405 for GET {url}, got {(int)response.StatusCode}.");
    }

    [Test]
    public async Task Responses_IncludeSecurityHeaders_AndHealthEndpointsReturnOkAnonymously()
    {
        using var client = factory.CreateNoRedirectClient();

        var loginResponse = await client.GetAsync("/Account/Login");
        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        using (Assert.Multiple())
        {
            await Assert.That(loginResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(loginResponse.Headers.GetValues("X-Content-Type-Options").Single()).IsEqualTo("nosniff");
            await Assert.That(loginResponse.Headers.GetValues("X-Frame-Options").Single()).IsEqualTo("DENY");
            await Assert.That(loginResponse.Headers.Contains("Referrer-Policy")).IsTrue();
            await Assert.That(loginResponse.Headers.Contains("Content-Security-Policy")).IsTrue();
            await Assert.That(loginResponse.Headers.GetValues("Content-Security-Policy").Single())
                .Contains("style-src 'self'")
                .And.DoesNotContain("'unsafe-inline'");
            await Assert.That(live.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(ready.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }
    }

    [Test]
    public async Task Login_ExceedingRateLimit_ReturnsTooManyRequests()
    {
        using var limitedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Redis", "");
            builder.UseSetting("Cache:AllowInMemoryFallback", "true");
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Redis"] = "",
                    ["Cache:AllowInMemoryFallback"] = "true",
                    ["RateLimiting:LoginPermitLimit"] = "2",
                    ["RateLimiting:LoginWindowSeconds"] = "60"
                }));
        });

        using var client = limitedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost")
        });

        var getLogin = await client.GetAsync("/Account/Login");
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await getLogin.Content.ReadAsStringAsync());

        HttpResponseMessage? thirdResponse = null;
        for (var i = 0; i < 3; i++)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["UserName"] = "nonexistent",
                ["Password"] = "WrongPass123",
                ["RememberMe"] = "false"
            });
            var resp = await client.PostAsync("/Account/Login", form);
            if (i < 2)
            {
                await Assert.That(resp.StatusCode).IsEqualTo(HttpStatusCode.OK);
                resp.Dispose();
            }
            else
            {
                thirdResponse = resp;
            }
        }

        await Assert.That(thirdResponse!.StatusCode).IsEqualTo(HttpStatusCode.TooManyRequests);
        thirdResponse.Dispose();
    }

    [Test]
    public async Task ProductionHomeError_PostWithoutAntiForgeryToken_ReturnsOk()
    {
        using var prodFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("DataProtection:AllowUnencryptedKeys", "true");
            builder.UseSetting("Cache:AllowInMemoryFallback", "true");
        });

        using var client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        using var emptyForm = new FormUrlEncodedContent([]);
        var response = await client.PostAsync("/Home/Error", emptyForm);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task ProductionStartup_WithoutRedis_OrWithInvalidKnownNetwork_FailsFast()
    {
        var missingRedisThrew = false;
        try
        {
            using var badRedisFactory = factory.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseSetting("DataProtection:AllowUnencryptedKeys", "true");
                builder.UseSetting("ConnectionStrings:Redis", "");
                builder.UseSetting("Cache:AllowInMemoryFallback", "false");
            });
            _ = badRedisFactory.CreateClient();
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Redis", StringComparison.OrdinalIgnoreCase))
        {
            missingRedisThrew = true;
        }

        var invalidCidrThrew = false;
        try
        {
            using var badCidrFactory = factory.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseSetting("DataProtection:AllowUnencryptedKeys", "true");
                builder.UseSetting("Cache:AllowInMemoryFallback", "true");
                builder.UseSetting("ForwardedHeaders:KnownNetworks:0", "not-a-cidr");
            });
            _ = badCidrFactory.CreateClient();
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("KnownNetworks", StringComparison.OrdinalIgnoreCase))
        {
            invalidCidrThrew = true;
        }

        using (Assert.Multiple())
        {
            await Assert.That(missingRedisThrew).IsTrue();
            await Assert.That(invalidCidrThrew).IsTrue();
        }
    }

    [Test]
    public async Task RestaurantAdministrationOrders_EnforcesAdminResRbac()
    {
        using var adminResClient = await factory.CreateAuthenticatedClientAsync("adminRes1", "Admin123");
        var okResponse = await adminResClient.GetAsync("/RestaurantAdministration/Orders");

        using var waiterClient = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var waiterResp = await waiterClient.GetAsync("/RestaurantAdministration/Orders");

        using var cookerClient = await factory.CreateAuthenticatedClientAsync("cooker1", "Cooker123");
        var cookerResp = await cookerClient.GetAsync("/RestaurantAdministration/Orders");

        using var adminIsClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var adminIsResp = await adminIsClient.GetAsync("/RestaurantAdministration/Orders");

        static bool IsDenied(HttpResponseMessage resp) =>
            resp.StatusCode == HttpStatusCode.Forbidden
            || (resp.StatusCode == HttpStatusCode.Redirect
                && resp.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true);

        using (Assert.Multiple())
        {
            await Assert.That(okResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(IsDenied(waiterResp)).IsTrue();
            await Assert.That(IsDenied(cookerResp)).IsTrue();
            await Assert.That(IsDenied(adminIsResp)).IsTrue();
        }
    }

    [Test]
    public async Task RedisLoginRateLimit_BlocksNormalizedLoginPaths_WhenRedisAvailable()
    {
        var redisConnection = Environment.GetEnvironmentVariable("TEST_REDIS_CONNECTION");
        if (string.IsNullOrWhiteSpace(redisConnection))
        {
            return;
        }

        var instanceName = $"WebRestaurantRateTest:{Guid.NewGuid():N}:";
        using var limitedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Redis", redisConnection);
            builder.UseSetting("Cache:InstanceName", instanceName);
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Redis"] = redisConnection,
                    ["Cache:InstanceName"] = instanceName,
                    ["RateLimiting:LoginPermitLimit"] = "2",
                    ["RateLimiting:LoginWindowSeconds"] = "60"
                }));
        });

        using var client = limitedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost")
        });

        var getLogin = await client.GetAsync("/Account/Login");
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await getLogin.Content.ReadAsStringAsync());

        async Task<HttpResponseMessage> PostLoginAsync(string path)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["UserName"] = "nonexistent",
                ["Password"] = "WrongPass123",
                ["RememberMe"] = "false"
            });
            return await client.PostAsync(path, form);
        }

        using var first = await PostLoginAsync("/Account/Login");
        using var second = await PostLoginAsync("/Account/Login/");
        using var third = await PostLoginAsync("/Account/Login/1");

        using (Assert.Multiple())
        {
            await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(third.StatusCode).IsEqualTo(HttpStatusCode.TooManyRequests);
            await Assert.That(third.Headers.RetryAfter).IsNotNull();
        }
    }

    [Test]
    public async Task PostgreSql_GistExclusionAndXminConcurrency_EnforcedAtDatabaseLayer()
    {
        if (!factory.IsPostgreSql)
        {
            return;
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
        var place = new Place { Number = 909 };
        var cat = await db.Categories.FirstAsync();
        var unit = await db.DishUnits.FirstAsync();
        var dish = new Dish { Name = "Postgres Xmin Dish", Weight = 100m, Cost = 50m, CategoryId = cat.Id, DishUnitId = unit.Id };
        db.AddRange(place, dish);
        await db.SaveChangesAsync();

        // Duplicate active normalized dish name hits unique partial index ix_dishes_normalized_name
        db.Dishes.Add(new Dish { Name = "POSTGRES XMIN DISH", Weight = 100m, Cost = 50m, CategoryId = cat.Id, DishUnitId = unit.Id });
        var uniqueFailed = false;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (db.IsUniqueOrExclusionViolation(ex))
        {
            uniqueFailed = true;
        }
        db.ChangeTracker.Clear();

        // Real PostgreSQL xmin optimistic concurrency conflict on Dish and Category
        var staleDishVersion = (await db.Dishes.AsNoTracking().SingleAsync(d => d.Id == dish.Id)).Version;
        var dishWriter = await db.Dishes.SingleAsync(d => d.Id == dish.Id);
        dishWriter.Cost = 60m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var dishStale = await db.Dishes.SingleAsync(d => d.Id == dish.Id);
        db.SetOriginalVersion(dishStale, staleDishVersion);
        dishStale.Cost = 70m;
        var dishXminConflict = false;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            dishXminConflict = true;
        }
        db.ChangeTracker.Clear();

        var staleCatVersion = (await db.Categories.AsNoTracking().SingleAsync(c => c.Id == cat.Id)).Version;
        var catWriter = await db.Categories.SingleAsync(c => c.Id == cat.Id);
        catWriter.Name = "Updated Cat " + Guid.NewGuid().ToString("N")[..4];
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var catStale = await db.Categories.SingleAsync(c => c.Id == cat.Id);
        db.SetOriginalVersion(catStale, staleCatVersion);
        catStale.Name = "Stale Cat " + Guid.NewGuid().ToString("N")[..4];
        var catXminConflict = false;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            catXminConflict = true;
        }
        db.ChangeTracker.Clear();

        // Half-open GiST ex_reservations_no_overlap [reserve_time, reserve_blocked_until)
        var start = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        db.Reservations.Add(new Reservation
        {
            PlaceId = place.Id,
            ReserverName = "Перший",
            ReserveTime = start,
            ReserveEndTime = start.AddHours(2),
            ReserveBlockedUntil = start.AddMinutes(135),
            IsActive = true,
            CreatedAt = start.AddDays(-1)
        });
        await db.SaveChangesAsync();

        db.Reservations.Add(new Reservation
        {
            PlaceId = place.Id,
            ReserverName = "У буфері",
            ReserveTime = start.AddMinutes(130),
            ReserveEndTime = start.AddMinutes(250),
            ReserveBlockedUntil = start.AddMinutes(265),
            IsActive = true,
            CreatedAt = start.AddDays(-1)
        });
        var gistFailed = false;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (db.IsUniqueOrExclusionViolation(ex))
        {
            gistFailed = true;
        }
        db.ChangeTracker.Clear();

        db.Reservations.Add(new Reservation
        {
            PlaceId = place.Id,
            ReserverName = "Рівно після буфера",
            ReserveTime = start.AddMinutes(135),
            ReserveEndTime = start.AddMinutes(255),
            ReserveBlockedUntil = start.AddMinutes(270),
            IsActive = true,
            CreatedAt = start.AddDays(-1)
        });
        await db.SaveChangesAsync();

        // Schema catalog audit: pg_constraint & pg_indexes
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        var constraints = new HashSet<string>(StringComparer.Ordinal);
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT conname FROM pg_constraint WHERE contype = 'x';";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                constraints.Add(reader.GetString(0));
            }
        }

        var indexes = new HashSet<string>(StringComparer.Ordinal);
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema();";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                indexes.Add(reader.GetString(0));
            }
        }

        using (Assert.Multiple())
        {
            await Assert.That(uniqueFailed).IsTrue();
            await Assert.That(dishXminConflict).IsTrue();
            await Assert.That(catXminConflict).IsTrue();
            await Assert.That(gistFailed).IsTrue();
            await Assert.That(constraints).Contains("ex_menu_plans_no_overlap");
            await Assert.That(constraints).Contains("ex_reservations_no_overlap");
            await Assert.That(indexes).Contains("ix_categories_normalized_name");
            await Assert.That(indexes).Contains("ix_dish_units_normalized_name");
            await Assert.That(indexes).Contains("ix_ingredient_units_normalized_name");
            await Assert.That(indexes).Contains("ix_dishes_normalized_name");
            await Assert.That(indexes).Contains("ix_ingredients_normalized_name");
            await Assert.That(indexes).Contains("ix_orders_user_id_idempotency_key");
            await Assert.That(indexes).Contains("ix_order_ingredients_user_id_idempotency_key");
        }
    }
}
