using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.Infrastructure.Seeding;

namespace WebApplicationRestaurant.PerformanceTests;

public sealed partial class ConcurrencyAndLoadTests
{
    private static readonly string? BasePostgresConnection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
    private static readonly string? RedisConnection = Environment.GetEnvironmentVariable("TEST_REDIS_CONNECTION");

    [Test]
    public async Task KitchenService_ConcurrentAccepts_OnSharedIngredients_HaveZeroConflictsOrDeadlocks()
    {
        if (string.IsNullOrWhiteSpace(BasePostgresConnection))
        {
            Skip.Test("TEST_POSTGRES_CONNECTION is not set; skipping PostgreSQL contention test.");
            return;
        }

        var (connStr, options) = await CreateIsolatedDbAsync();
        try
        {
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));
            int ingAId, ingBId, dishId;
            var orderIds = new List<int>(20);
            string cookerId;

            await using (var db = new ApplicationContext(options))
            {
                var cat = new Category { Name = "Гарячі" };
                var du = new DishUnit { Name = "порція" };
                var iu = new IngredientUnit { Name = "кг" };
                var place = new Place { Number = 1 };
                var waiter = new User { Id = "cw-1", UserName = "cw1", NormalizedUserName = "CW1", Email = "cw1@test.local", NormalizedEmail = "CW1@TEST.LOCAL", Name = "О", Surname = "В" };
                var cooker = new User { Id = "cc-1", UserName = "cc1", NormalizedUserName = "CC1", Email = "cc1@test.local", NormalizedEmail = "CC1@TEST.LOCAL", Name = "К", Surname = "Т" };
                cookerId = cooker.Id;
                db.AddRange(cat, du, iu, place, waiter, cooker);
                await db.SaveChangesAsync();

                var ingA = new Ingredient { Name = "Інгр A", Count = 100m, DeliveryDate = clock.Today, IngredientUnitId = iu.Id };
                var ingB = new Ingredient { Name = "Інгр B", Count = 100m, DeliveryDate = clock.Today, IngredientUnitId = iu.Id };
                db.AddRange(ingA, ingB);
                await db.SaveChangesAsync();
                ingAId = ingA.Id;
                ingBId = ingB.Id;

                var dish = new Dish
                {
                    Name = "Спільна страва",
                    Weight = 300m,
                    Cost = 200m,
                    CategoryId = cat.Id,
                    DishUnitId = du.Id,
                    RecipeItems =
                    [
                        new RecipeItem { IngredientId = ingA.Id, Quantity = 0.5m },
                        new RecipeItem { IngredientId = ingB.Id, Quantity = 0.25m }
                    ]
                };
                db.Dishes.Add(dish);
                await db.SaveChangesAsync();
                dishId = dish.Id;

                for (var i = 0; i < 20; i++)
                {
                    var order = new Order
                    {
                        CreateTime = clock.UtcNow,
                        PlaceId = place.Id,
                        UserId = waiter.Id,
                        Status = CustomerOrderStatus.Open,
                        Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 200m, Status = DishPreparationStatus.Awaiting }]
                    };
                    order.RecalculateAmount();
                    db.Orders.Add(order);
                    await db.SaveChangesAsync();
                    orderIds.Add(order.Id);
                }
            }

            var tasks = orderIds.Select(async orderId =>
            {
                await using var ctx = new ApplicationContext(options);
                var svc = new KitchenService(ctx, NullLogger<KitchenService>.Instance);
                return await svc.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);
            });

            var results = await Task.WhenAll(tasks);

            await using var verifyDb = new ApplicationContext(options);
            var finalA = await verifyDb.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingAId);
            var finalB = await verifyDb.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingBId);

            using (Assert.Multiple())
            {
                await Assert.That(results.Count(r => r.IsSuccess)).IsEqualTo(20);
                await Assert.That(results.Count(r => r.Status == ResultStatus.Conflict)).IsEqualTo(0);
                await Assert.That(finalA.Count).IsEqualTo(90.0m);
                await Assert.That(finalB.Count).IsEqualTo(95.0m);
            }
        }
        finally
        {
            await DropIsolatedDbAsync(options);
        }
    }

    [Test]
    public async Task KitchenAndProcurement_ConcurrentStockMutations_ReconcileExactly()
    {
        if (string.IsNullOrWhiteSpace(BasePostgresConnection))
        {
            Skip.Test("TEST_POSTGRES_CONNECTION is not set; skipping PostgreSQL mixed contention test.");
            return;
        }

        var (_, options) = await CreateIsolatedDbAsync();
        try
        {
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));
            int ingAId, ingBId, dishId;
            var customerOrderIds = new List<int>(10);
            var procurementOrderIds = new List<int>(10);
            string cookerId;

            await using (var db = new ApplicationContext(options))
            {
                var cat = new Category { Name = "Мікс" };
                var du = new DishUnit { Name = "порція" };
                var iu = new IngredientUnit { Name = "кг" };
                var place = new Place { Number = 1 };
                var waiter = new User { Id = "mw-1", UserName = "mw1", NormalizedUserName = "MW1", Email = "mw1@test.local", NormalizedEmail = "MW1@TEST.LOCAL", Name = "О", Surname = "В" };
                var cooker = new User { Id = "mc-1", UserName = "mc1", NormalizedUserName = "MC1", Email = "mc1@test.local", NormalizedEmail = "MC1@TEST.LOCAL", Name = "К", Surname = "Т" };
                cookerId = cooker.Id;
                db.AddRange(cat, du, iu, place, waiter, cooker);
                await db.SaveChangesAsync();

                var ingA = new Ingredient { Name = "Мікс A", Count = 50m, DeliveryDate = clock.Today, IngredientUnitId = iu.Id };
                var ingB = new Ingredient { Name = "Мікс B", Count = 50m, DeliveryDate = clock.Today, IngredientUnitId = iu.Id };
                db.AddRange(ingA, ingB);
                await db.SaveChangesAsync();
                ingAId = ingA.Id;
                ingBId = ingB.Id;

                var dish = new Dish
                {
                    Name = "Мікс страва",
                    Weight = 300m,
                    Cost = 150m,
                    CategoryId = cat.Id,
                    DishUnitId = du.Id,
                    RecipeItems =
                    [
                        new RecipeItem { IngredientId = ingA.Id, Quantity = 1.0m },
                        new RecipeItem { IngredientId = ingB.Id, Quantity = 1.0m }
                    ]
                };
                db.Dishes.Add(dish);
                await db.SaveChangesAsync();
                dishId = dish.Id;

                for (var i = 0; i < 10; i++)
                {
                    var order = new Order
                    {
                        CreateTime = clock.UtcNow,
                        PlaceId = place.Id,
                        UserId = waiter.Id,
                        Status = CustomerOrderStatus.Open,
                        Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 150m, Status = DishPreparationStatus.Awaiting }]
                    };
                    order.RecalculateAmount();
                    db.Orders.Add(order);

                    // Reverse ingredient order inside procurement items to test canonical sorted locking against deadlocks.
                    var proc = new OrderIngredients
                    {
                        CreateDate = clock.UtcNow,
                        OrderDate = clock.Today,
                        Status = IngredientOrderStatus.Open,
                        UserId = cooker.Id,
                        Items =
                        [
                            new OrderIngredientsItem { IngredientId = ingB.Id, Count = 2.5m },
                            new OrderIngredientsItem { IngredientId = ingA.Id, Count = 2.5m }
                        ]
                    };
                    db.OrderIngredients.Add(proc);
                    await db.SaveChangesAsync();
                    customerOrderIds.Add(order.Id);
                    procurementOrderIds.Add(proc.Id);
                }
            }

            var kitchenTasks = customerOrderIds.Select(async orderId =>
            {
                await using var ctx = new ApplicationContext(options);
                var svc = new KitchenService(ctx, NullLogger<KitchenService>.Instance);
                return await svc.TransitionDishStatusAsync(orderId, dishId, DishPreparationStatus.Accepted, cookerId);
            });

            var procurementTasks = procurementOrderIds.Select(async procId =>
            {
                await using var ctx = new ApplicationContext(options);
                var svc = new IngredientOrderService(ctx, null!, clock, NullLogger<IngredientOrderService>.Instance);
                return await svc.CloseOrderAndReplenishStockAsync(procId);
            });

            var allResults = await Task.WhenAll(kitchenTasks.Concat(procurementTasks));

            await using var verifyDb = new ApplicationContext(options);
            var finalA = await verifyDb.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingAId);
            var finalB = await verifyDb.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingBId);

            using (Assert.Multiple())
            {
                await Assert.That(allResults.Count(r => r.IsSuccess)).IsEqualTo(20);
                await Assert.That(allResults.Count(r => r.Status == ResultStatus.Conflict)).IsEqualTo(0);
                await Assert.That(finalA.Count).IsEqualTo(65.0m);
                await Assert.That(finalB.Count).IsEqualTo(65.0m);
            }
        }
        finally
        {
            await DropIsolatedDbAsync(options);
        }
    }

    [Test]
    public async Task TableReservationService_ConcurrentOverlappingBookings_AllowsExactlyOne()
    {
        if (string.IsNullOrWhiteSpace(BasePostgresConnection))
        {
            Skip.Test("TEST_POSTGRES_CONNECTION is not set; skipping PostgreSQL reservation contention test.");
            return;
        }

        var (_, options) = await CreateIsolatedDbAsync();
        try
        {
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));
            var resOptions = Options.Create(new ReservationOptions
            {
                ReservationDurationMinutes = 120,
                ReservationBufferMinutes = 15
            });
            int placeId;

            await using (var db = new ApplicationContext(options))
            {
                var place = new Place { Number = 10 };
                db.Places.Add(place);
                await db.SaveChangesAsync();
                placeId = place.Id;
            }

            var targetTime = new DateTime(2026, 12, 30, 18, 0, 0, DateTimeKind.Unspecified);
            var tasks = Enumerable.Range(0, 15).Select(async i =>
            {
                await using var ctx = new ApplicationContext(options);
                var svc = new TableReservationService(ctx, clock, NullLogger<TableReservationService>.Instance, resOptions);
                return await svc.BookTableAsync(new CreateReservationDto
                {
                    PlaceId = placeId,
                    ReserverName = $"Гість {i}",
                    ReserveTime = targetTime.AddMinutes(i * 2)
                });
            });

            var results = await Task.WhenAll(tasks);

            await using var afterCtx = new ApplicationContext(options);
            var afterSvc = new TableReservationService(afterCtx, clock, NullLogger<TableReservationService>.Instance, resOptions);
            var winnerId = results.Single(r => r.IsSuccess).Value;
            var winner = await afterCtx.Reservations.AsNoTracking().SingleAsync(r => r.Id == winnerId);
            var afterBuffer = await afterSvc.BookTableAsync(new CreateReservationDto
            {
                PlaceId = placeId,
                ReserverName = "Після буфера",
                ReserveTime = winner.ReserveBlockedUntil.UtcDateTime
            });

            using (Assert.Multiple())
            {
                await Assert.That(results.Count(r => r.IsSuccess)).IsEqualTo(1);
                await Assert.That(results.Count(r => r.Status == ResultStatus.ValidationError)).IsEqualTo(14);
                await Assert.That(afterBuffer.IsSuccess).IsTrue();
            }
        }
        finally
        {
            await DropIsolatedDbAsync(options);
        }
    }

    [Test]
    public async Task RedisCart_ConcurrentAddToCart_And_MixedHttpBurst_SucceedWithout5xx()
    {
        if (string.IsNullOrWhiteSpace(BasePostgresConnection) || string.IsNullOrWhiteSpace(RedisConnection))
        {
            Skip.Test("TEST_POSTGRES_CONNECTION and TEST_REDIS_CONNECTION are required for Redis/HTTP load test.");
            return;
        }

        await using var factory = new PerfWebApplicationFactory(BasePostgresConnection, RedisConnection);
        await factory.InitializeAsync();

        int dishId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var clock = scope.ServiceProvider.GetRequiredService<IRestaurantClock>();
            var cat = await db.Categories.FirstAsync();
            var unit = await db.DishUnits.FirstAsync();
            var dish = new Dish { Name = "Навантажувальна страва", Weight = 250m, Cost = 110m, CategoryId = cat.Id, DishUnitId = unit.Id };
            var plan = new MenuPlan
            {
                PlanStartDate = clock.Today.AddDays(-1),
                PlanEndDate = clock.Today.AddDays(1),
                Dishes = [dish]
            };
            db.AddRange(dish, plan);
            await db.SaveChangesAsync();
            dishId = dish.Id;
        }

        // 1. 10 concurrent AddToCart POSTs against real Redis Lua script -> final quantity must equal 10.
        using var waiterClient = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var orderPageHtml = await (await waiterClient.GetAsync("/Waiter/Ordering")).Content.ReadAsStringAsync();
        var token = PerfWebApplicationFactory.ExtractAntiForgeryToken(orderPageHtml);

        var cartTasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["id"] = dishId.ToString()
            });
            using var resp = await waiterClient.PostAsync("/Waiter/Ordering/AddToCart", form);
            return resp.StatusCode;
        });

        var cartStatuses = await Task.WhenAll(cartTasks);
        var cartHtml = await (await waiterClient.GetAsync("/Waiter/Ordering/GoToCart")).Content.ReadAsStringAsync();

        using (Assert.Multiple())
        {
            await Assert.That(cartStatuses.All(s => s == HttpStatusCode.Redirect)).IsTrue();
            await Assert.That(cartHtml).Contains("value=\"10\"");
        }

        // 2. Mixed concurrent HTTP burst (120 requests across 4 roles).
        using var adminIsClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        using var adminResClient = await factory.CreateAuthenticatedClientAsync("adminRes1", "Admin123");
        using var cookerClient = await factory.CreateAuthenticatedClientAsync("cooker1", "Cooker123");

        var targets = new (HttpClient Client, string Url)[]
        {
            (adminIsClient, "/Administration/Dishes"),
            (adminResClient, "/RestaurantAdministration/Orders"),
            (waiterClient, "/Waiter/BookingTables"),
            (cookerClient, "/Cooker/ChangingDishStatuses")
        };

        var latencies = new ConcurrentBag<double>();
        var serverErrors = new ConcurrentBag<string>();
        var swTotal = Stopwatch.StartNew();

        var burstTasks = Enumerable.Range(0, 120).Select(async i =>
        {
            var (client, url) = targets[i % targets.Length];
            var sw = Stopwatch.StartNew();
            using var resp = await client.GetAsync(url);
            sw.Stop();
            latencies.Add(sw.Elapsed.TotalMilliseconds);
            if ((int)resp.StatusCode >= 500 || resp.StatusCode != HttpStatusCode.OK)
            {
                serverErrors.Add($"{url} -> {(int)resp.StatusCode}");
            }
        });

        await Task.WhenAll(burstTasks);
        swTotal.Stop();

        var sorted = latencies.OrderBy(x => x).ToArray();
        double Percentile(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        var rps = sorted.Length / Math.Max(0.001, swTotal.Elapsed.TotalSeconds);

        Console.WriteLine();
        Console.WriteLine("=== Mixed HTTP Load Burst (120 concurrent requests across 4 roles) ===");
        Console.WriteLine($"Total: {swTotal.Elapsed.TotalMilliseconds:F1} ms | Throughput: {rps:F1} req/s | p50: {Percentile(0.50):F1} ms | p95: {Percentile(0.95):F1} ms | p99: {Percentile(0.99):F1} ms");
        Console.WriteLine();

        await Assert.That(serverErrors).IsEmpty();
    }

    private static async Task<(string ConnectionString, DbContextOptions<ApplicationContext> Options)> CreateIsolatedDbAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(BasePostgresConnection!)
        {
            Database = $"dbrestaurant_load_{Guid.NewGuid():N}"
        };
        var options = new DbContextOptionsBuilder<ApplicationContext>()
            .UseNpgsql(builder.ConnectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(ApplicationContext).Assembly.GetName().Name))
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var db = new ApplicationContext(options);
        await db.Database.MigrateAsync();
        return (builder.ConnectionString, options);
    }

    private static async Task DropIsolatedDbAsync(DbContextOptions<ApplicationContext> options)
    {
        NpgsqlConnection.ClearAllPools();
        try
        {
            await using var db = new ApplicationContext(options);
            await db.Database.EnsureDeletedAsync();
        }
        catch
        {
            // Best-effort cleanup.
        }
        NpgsqlConnection.ClearAllPools();
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IRestaurantClock
    {
        public DateTimeOffset UtcNow => utcNow;
        public DateTimeOffset LocalNow => utcNow;
        public DateOnly Today => DateOnly.FromDateTime(utcNow.UtcDateTime);
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
        public DateTimeOffset ToRestaurantTime(DateTimeOffset utcTime) => utcTime.ToUniversalTime();
        public DateTimeOffset ToUtc(DateTime localTime) => DateTime.SpecifyKind(localTime, DateTimeKind.Utc);
    }

    private sealed partial class PerfWebApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _postgresConnectionString;
        private readonly string _redisConnectionString;

        public PerfWebApplicationFactory(string basePostgresConnection, string redisConnection)
        {
            var builder = new NpgsqlConnectionStringBuilder(basePostgresConnection)
            {
                Database = $"dbrestaurant_httpload_{Guid.NewGuid():N}"
            };
            _postgresConnectionString = builder.ConnectionString;
            _redisConnectionString = redisConnection;
        }

        public async Task InitializeAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            await db.Database.MigrateAsync();
            var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
            await initializer.InitializeAsync(applyMigrations: false);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            var instanceName = $"WebRestaurantPerf:{Guid.NewGuid():N}:";
            builder.UseSetting("ConnectionStrings:Redis", _redisConnectionString);
            builder.UseSetting("Cache:InstanceName", instanceName);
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
                    ["ConnectionStrings:Redis"] = _redisConnectionString,
                    ["Cache:InstanceName"] = instanceName,
                    ["RateLimiting:LoginPermitLimit"] = "100",
                    ["RateLimiting:LoginWindowSeconds"] = "60"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<ApplicationContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationContext>>();
                services.RemoveAll<ApplicationContext>();
                services.AddDbContext<ApplicationContext>(options =>
                    options.UseNpgsql(_postgresConnectionString, npgsql =>
                    {
                        npgsql.MigrationsAssembly(typeof(ApplicationContext).Assembly.GetName().Name);
                        npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
                    }).UseSnakeCaseNamingConvention());
            });
        }

        public async Task<HttpClient> CreateAuthenticatedClientAsync(string userName, string password)
        {
            var client = CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
                BaseAddress = new Uri("https://localhost")
            });
            var loginHtml = await (await client.GetAsync("/Account/Login")).Content.ReadAsStringAsync();
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = ExtractAntiForgeryToken(loginHtml),
                ["UserName"] = userName,
                ["Password"] = password,
                ["RememberMe"] = "false"
            });
            var resp = await client.PostAsync("/Account/Login", form);
            if (resp.StatusCode != HttpStatusCode.Redirect)
            {
                throw new InvalidOperationException($"Login failed for {userName}: {(int)resp.StatusCode}");
            }

            return client;
        }

        public static string ExtractAntiForgeryToken(string html)
        {
            var match = AntiForgeryTokenRegex().Match(html);
            return match.Success
                ? match.Groups["token"].Value
                : throw new InvalidOperationException("Anti-forgery token not found.");
        }

        public override async ValueTask DisposeAsync()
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
                // Best-effort cleanup.
            }

            await base.DisposeAsync();
        }

        [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"(?<token>[^\"]+)\"", RegexOptions.IgnoreCase)]
        private static partial Regex AntiForgeryTokenRegex();
    }
}
