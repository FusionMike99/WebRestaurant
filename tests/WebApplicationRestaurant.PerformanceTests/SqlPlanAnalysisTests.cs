using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Application.Services.MenuPlanning;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Infrastructure.Data;

namespace WebApplicationRestaurant.PerformanceTests;

public sealed class SqlPlanAnalysisTests
{
    private static readonly string? BasePostgresConnection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");

    [Test]
    public async Task HotQueries_UseExpectedIndexes_AndAvoidSeqScansOnLargeTables()
    {
        if (string.IsNullOrWhiteSpace(BasePostgresConnection))
        {
            Skip.Test("TEST_POSTGRES_CONNECTION is not set; skipping PostgreSQL EXPLAIN plan analysis.");
            return;
        }

        var dbName = $"dbrestaurant_perf_{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(BasePostgresConnection) { Database = dbName };
        var connectionString = builder.ConnectionString;
        var interceptor = new QueryCaptureInterceptor();

        var clock = new FixedClock(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));
        var options = new DbContextOptionsBuilder<ApplicationContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(ApplicationContext).Assembly.GetName().Name))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(interceptor)
            .Options;

        await using var setupContext = new ApplicationContext(options);
        try
        {
            await setupContext.Database.MigrateAsync();
            var seed = await SeedLargeDatasetAsync(setupContext, clock);

            // Force planner statistics to reflect the seeded row distribution.
            await setupContext.Database.ExecuteSqlRawAsync("ANALYZE;");

            var reservationOptions = Options.Create(new ReservationOptions
            {
                ReservationDurationMinutes = 120,
                ReservationBufferMinutes = 15
            });

            var results = new List<PlanSummary>();

            // 1. TableReservationService.GetPlacesPageAsync
            await using (var ctx = new ApplicationContext(options))
            {
                interceptor.Clear();
                var svc = new TableReservationService(ctx, clock, NullLogger<TableReservationService>.Instance, reservationOptions);
                var page = await svc.GetPlacesPageAsync(1, 20);
                await Assert.That(page.Items.Count).IsEqualTo(20);
                await Assert.That(interceptor.Captured.Count).IsLessThanOrEqualTo(3);

                var reservationQuery = interceptor.Captured.Last(q => q.Sql.Contains("reservations", StringComparison.OrdinalIgnoreCase));
                results.Add(await ExplainAsync(connectionString, "GetPlacesPageAsync (reservations batch)", reservationQuery, ["reservations"]));
            }

            // 2. KitchenService.GetPendingDishesAsync
            await using (var ctx = new ApplicationContext(options))
            {
                interceptor.Clear();
                var svc = new KitchenService(ctx, NullLogger<KitchenService>.Instance);
                var page = await svc.GetPendingDishesAsync(1, 20);
                await Assert.That(page.Items.Count).IsEqualTo(20);

                var pendingQuery = interceptor.Captured.Last(q => q.Sql.Contains("order_items", StringComparison.OrdinalIgnoreCase) && q.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase));
                results.Add(await ExplainAsync(connectionString, "GetPendingDishesAsync (page)", pendingQuery, ["orders", "order_items"]));
            }

            // 3. OrderService.GetWaiterOrdersAsync
            await using (var ctx = new ApplicationContext(options))
            {
                interceptor.Clear();
                var svc = new OrderService(ctx, null!, null!, clock, NullLogger<OrderService>.Instance);
                var page = await svc.GetWaiterOrdersAsync(seed.WaiterId, 1, 20);
                await Assert.That(page.Items.Count).IsEqualTo(20);

                var ordersQuery = interceptor.Captured.Last(q => q.Sql.Contains("orders", StringComparison.OrdinalIgnoreCase) && q.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase));
                results.Add(await ExplainAsync(connectionString, "GetWaiterOrdersAsync (page)", ordersQuery, ["orders"]));
            }

            // 4. MenuPlanService.GetActiveMenuDishesAsync
            await using (var ctx = new ApplicationContext(options))
            {
                interceptor.Clear();
                var svc = new MenuPlanService(ctx, NullLogger<MenuPlanService>.Instance);
                var dishes = await svc.GetActiveMenuDishesAsync(clock.Today);
                await Assert.That(dishes.Count).IsGreaterThan(0);

                var menuQuery = interceptor.Captured.Last(q => q.Sql.Contains("menu_plans", StringComparison.OrdinalIgnoreCase));
                results.Add(await ExplainAsync(connectionString, "GetActiveMenuDishesAsync", menuQuery, ["reservations", "orders", "order_items"]));
            }

            // 5. Catalog duplicate check on dishes.normalized_name
            await using (var ctx = new ApplicationContext(options))
            {
                interceptor.Clear();
                var svc = new DishService(ctx, NullLogger<DishService>.Instance);
                var dup = await svc.CreateAsync(new DishEditDto
                {
                    Name = seed.ExistingDishName.ToUpperInvariant(),
                    CategoryId = seed.CategoryId,
                    DishUnitId = seed.DishUnitId,
                    Weight = 200m,
                    Cost = 100m
                });
                await Assert.That(dup.Status).IsEqualTo(ResultStatus.ValidationError);

                var dupQuery = interceptor.Captured.First(q => q.Sql.Contains("normalized_name", StringComparison.OrdinalIgnoreCase));
                results.Add(await ExplainAsync(connectionString, "DishService duplicate (normalized_name)", dupQuery, ["dishes"]));
            }

            // 6. TableReservationService.BookTableAsync overlap conflict check
            await using (var ctx = new ApplicationContext(options))
            {
                interceptor.Clear();
                var svc = new TableReservationService(ctx, clock, NullLogger<TableReservationService>.Instance, reservationOptions);
                var conflict = await svc.BookTableAsync(new CreateReservationDto
                {
                    PlaceId = seed.PlaceId,
                    ReserverName = "Конфлікт",
                    ReserveTime = seed.FutureReservationUtc.UtcDateTime
                });
                await Assert.That(conflict.Status).IsEqualTo(ResultStatus.ValidationError);

                var overlapQuery = interceptor.Captured.Last(q => q.Sql.Contains("reservations", StringComparison.OrdinalIgnoreCase));
                results.Add(await ExplainAsync(connectionString, "BookTableAsync overlap check", overlapQuery, ["reservations"]));
            }

            Console.WriteLine();
            Console.WriteLine("=== PostgreSQL EXPLAIN (ANALYZE, BUFFERS) Summary ===");
            Console.WriteLine("| Query | Exec (ms) | Shared Hit | Shared Read | Scans |");
            Console.WriteLine("| :--- | ---: | ---: | ---: | :--- |");
            foreach (var r in results)
            {
                Console.WriteLine($"| {r.Name} | {r.ExecutionMs:F3} | {r.SharedHit} | {r.SharedRead} | {string.Join("; ", r.Scans)} |");
            }
            Console.WriteLine();

            foreach (var r in results)
            {
                await Assert.That(r.ForbiddenSeqScans)
                    .IsEmpty()
                    .Because($"Query '{r.Name}' performed Seq Scan on large table(s): {string.Join(", ", r.ForbiddenSeqScans)}. Scans: {string.Join("; ", r.Scans)}");
            }

            var dupPlan = results.Single(r => r.Name == "DishService duplicate (normalized_name)");
            await Assert.That(string.Join("; ", dupPlan.Scans))
                .Contains("ix_dishes_normalized_name");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            try
            {
                await setupContext.Database.EnsureDeletedAsync();
            }
            catch
            {
                // Best-effort cleanup.
            }
            NpgsqlConnection.ClearAllPools();
        }
    }

    private static async Task<SeedInfo> SeedLargeDatasetAsync(ApplicationContext db, IRestaurantClock clock)
    {
        var categories = Enumerable.Range(1, 10).Select(i => new Category { Name = $"Категорія {i}" }).ToList();
        var dishUnits = Enumerable.Range(1, 5).Select(i => new DishUnit { Name = $"Од. страви {i}" }).ToList();
        var ingUnits = Enumerable.Range(1, 5).Select(i => new IngredientUnit { Name = $"Од. інгр. {i}" }).ToList();
        var places = Enumerable.Range(1, 50).Select(i => new Place { Number = i }).ToList();
        var waiters = Enumerable.Range(1, 5).Select(i => new User
        {
            Id = $"perf-waiter-{i}",
            UserName = $"perf_waiter_{i}",
            NormalizedUserName = $"PERF_WAITER_{i}",
            Email = $"pw{i}@perf.local",
            NormalizedEmail = $"PW{i}@PERF.LOCAL",
            Name = $"Офіціант{i}",
            Surname = "Тест",
            IsActive = true
        }).ToList();
        var cookers = Enumerable.Range(1, 5).Select(i => new User
        {
            Id = $"perf-cooker-{i}",
            UserName = $"perf_cooker_{i}",
            NormalizedUserName = $"PERF_COOKER_{i}",
            Email = $"pc{i}@perf.local",
            NormalizedEmail = $"PC{i}@PERF.LOCAL",
            Name = $"Кухар{i}",
            Surname = "Тест",
            IsActive = true
        }).ToList();

        db.AddRange(categories);
        db.AddRange(dishUnits);
        db.AddRange(ingUnits);
        db.AddRange(places);
        db.AddRange(waiters);
        db.AddRange(cookers);
        await db.SaveChangesAsync();

        var ingredients = Enumerable.Range(1, 150).Select(i => new Ingredient
        {
            Name = $"Інгредієнт {i:D3}",
            Count = 1000m,
            DeliveryDate = clock.Today,
            IngredientUnitId = ingUnits[i % ingUnits.Count].Id
        }).ToList();
        db.Ingredients.AddRange(ingredients);
        await db.SaveChangesAsync();

        var dishes = Enumerable.Range(1, 2000).Select(i => new Dish
        {
            Name = $"Страва {i:D4}",
            Weight = 250m,
            Cost = 100m + (i % 500),
            CategoryId = categories[i % categories.Count].Id,
            DishUnitId = dishUnits[i % dishUnits.Count].Id,
            RecipeItems =
            [
                new RecipeItem { IngredientId = ingredients[i % ingredients.Count].Id, Quantity = 0.1m },
                new RecipeItem { IngredientId = ingredients[(i + 1) % ingredients.Count].Id, Quantity = 0.05m }
            ]
        }).ToList();
        db.Dishes.AddRange(dishes);
        await db.SaveChangesAsync();

        // 50 non-overlapping menu plans; plan 0 spans today.
        var menuPlans = new List<MenuPlan>(50);
        menuPlans.Add(new MenuPlan
        {
            PlanStartDate = clock.Today.AddDays(-3),
            PlanEndDate = clock.Today.AddDays(3),
            Dishes = dishes.Take(40).ToList()
        });
        var cursorEnd = clock.Today.AddDays(-4);
        for (var i = 1; i < 50; i++)
        {
            var start = cursorEnd.AddDays(-6);
            menuPlans.Add(new MenuPlan
            {
                PlanStartDate = start,
                PlanEndDate = cursorEnd
            });
            cursorEnd = start.AddDays(-1);
        }
        db.MenuPlans.AddRange(menuPlans);

        // 500 schedules (5 waiters x 100 consecutive dates).
        var schedules = new List<Schedule>(500);
        foreach (var w in waiters)
        {
            for (var d = 0; d < 100; d++)
            {
                schedules.Add(new Schedule
                {
                    UserId = w.Id,
                    WorkingDate = clock.Today.AddDays(-d)
                });
            }
        }
        db.Schedules.AddRange(schedules);
        await db.SaveChangesAsync();

        // 5,000 historical + 500 future active reservations (non-overlapping 3h stride per place).
        var reservations = new List<Reservation>(5500);
        var histBase = clock.UtcNow.AddDays(-120);
        for (var i = 0; i < 5000; i++)
        {
            var place = places[i % places.Count];
            var slot = i / places.Count;
            var start = histBase.AddHours(slot * 3);
            reservations.Add(new Reservation
            {
                PlaceId = place.Id,
                ReserverName = $"Гість Іст {i}",
                ReserveTime = start,
                ReserveEndTime = start.AddHours(2),
                ReserveBlockedUntil = start.AddMinutes(135),
                IsActive = i % 5 != 0,
                CreatedAt = start.AddDays(-1)
            });
        }

        var futBase = clock.UtcNow.AddHours(2);
        DateTimeOffset sampleFutureUtc = futBase;
        for (var i = 0; i < 500; i++)
        {
            var place = places[i % places.Count];
            var slot = i / places.Count;
            var start = futBase.AddHours(slot * 3);
            if (i == 0)
            {
                sampleFutureUtc = start;
            }
            reservations.Add(new Reservation
            {
                PlaceId = place.Id,
                ReserverName = $"Гість Майб {i}",
                ReserveTime = start,
                ReserveEndTime = start.AddHours(2),
                ReserveBlockedUntil = start.AddMinutes(135),
                IsActive = true,
                CreatedAt = clock.UtcNow.AddHours(-1)
            });
        }
        db.Reservations.AddRange(reservations);
        await db.SaveChangesAsync();

        // 2,000 historical + 100 open orders (~6,300 order items).
        var orders = new List<Order>(2100);
        for (var i = 0; i < 2000; i++)
        {
            var isClosed = i % 10 != 0;
            var created = clock.UtcNow.AddMinutes(-(i + 120));
            var order = new Order
            {
                CreateTime = created,
                PlaceId = places[i % places.Count].Id,
                UserId = waiters[i % waiters.Count].Id,
                Status = isClosed ? CustomerOrderStatus.Closed : CustomerOrderStatus.Cancelled,
                Items =
                [
                    new OrderItem { DishId = dishes[i % dishes.Count].Id, Count = 1, UnitPrice = 120m, Status = isClosed ? DishPreparationStatus.Ready : DishPreparationStatus.Awaiting, CookerUserId = isClosed ? cookers[i % cookers.Count].Id : null },
                    new OrderItem { DishId = dishes[(i + 1) % dishes.Count].Id, Count = 2, UnitPrice = 80m, Status = isClosed ? DishPreparationStatus.Ready : DishPreparationStatus.Awaiting, CookerUserId = isClosed ? cookers[i % cookers.Count].Id : null },
                    new OrderItem { DishId = dishes[(i + 2) % dishes.Count].Id, Count = 1, UnitPrice = 95m, Status = isClosed ? DishPreparationStatus.Ready : DishPreparationStatus.Awaiting, CookerUserId = isClosed ? cookers[i % cookers.Count].Id : null }
                ]
            };
            order.RecalculateAmount();
            orders.Add(order);
            db.Entry(order).Property(o => o.FinishTime).CurrentValue = created.AddMinutes(45);
        }

        for (var i = 0; i < 100; i++)
        {
            var created = clock.UtcNow.AddMinutes(-(i + 1));
            var order = new Order
            {
                CreateTime = created,
                PlaceId = places[i % places.Count].Id,
                UserId = waiters[i % waiters.Count].Id,
                Status = CustomerOrderStatus.Open,
                Items =
                [
                    new OrderItem { DishId = dishes[i % dishes.Count].Id, Count = 1, UnitPrice = 120m, Status = DishPreparationStatus.Awaiting },
                    new OrderItem { DishId = dishes[(i + 1) % dishes.Count].Id, Count = 1, UnitPrice = 140m, Status = DishPreparationStatus.Accepted, CookerUserId = cookers[i % cookers.Count].Id },
                    new OrderItem { DishId = dishes[(i + 2) % dishes.Count].Id, Count = 1, UnitPrice = 90m, Status = DishPreparationStatus.Ready, CookerUserId = cookers[i % cookers.Count].Id }
                ]
            };
            order.RecalculateAmount();
            orders.Add(order);
        }

        db.Orders.AddRange(orders);
        await db.SaveChangesAsync();

        return new SeedInfo(
            waiters[0].Id,
            categories[0].Id,
            dishUnits[0].Id,
            dishes[10].Name,
            places[0].Id,
            sampleFutureUtc);
    }

    private static async Task<PlanSummary> ExplainAsync(
        string connectionString,
        string name,
        CapturedQuery query,
        IReadOnlyCollection<string> largeTables)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) {query.Sql}", conn);
        foreach (var param in query.Parameters)
        {
            cmd.Parameters.Add(param.Clone());
        }

        var jsonText = (string)(await cmd.ExecuteScalarAsync())!;
        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement[0];
        var executionMs = root.TryGetProperty("Execution Time", out var execEl) ? execEl.GetDouble() : 0d;
        var plan = root.GetProperty("Plan");
        var sharedHit = plan.TryGetProperty("Shared Hit Blocks", out var hitEl) ? hitEl.GetInt64() : 0L;
        var sharedRead = plan.TryGetProperty("Shared Read Blocks", out var readEl) ? readEl.GetInt64() : 0L;

        var scans = new List<string>();
        var forbiddenSeqScans = new List<string>();
        CollectScans(plan, largeTables, scans, forbiddenSeqScans);

        return new PlanSummary(name, executionMs, sharedHit, sharedRead, scans, forbiddenSeqScans);
    }

    private static void CollectScans(
        JsonElement node,
        IReadOnlyCollection<string> largeTables,
        List<string> scans,
        List<string> forbiddenSeqScans)
    {
        var nodeType = node.TryGetProperty("Node Type", out var nt) ? nt.GetString() ?? "" : "";
        var relation = node.TryGetProperty("Relation Name", out var rel) ? rel.GetString() : null;
        var indexName = node.TryGetProperty("Index Name", out var idx) ? idx.GetString() : null;

        if (nodeType.Contains("Scan", StringComparison.Ordinal))
        {
            var label = indexName is not null
                ? $"{nodeType}({relation} via {indexName})"
                : $"{nodeType}({relation})";
            scans.Add(label);

            if (string.Equals(nodeType, "Seq Scan", StringComparison.Ordinal)
                && relation is not null
                && largeTables.Contains(relation, StringComparer.OrdinalIgnoreCase))
            {
                forbiddenSeqScans.Add(relation);
            }
        }

        if (node.TryGetProperty("Plans", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                CollectScans(child, largeTables, scans, forbiddenSeqScans);
            }
        }
    }

    private sealed record SeedInfo(
        string WaiterId,
        int CategoryId,
        int DishUnitId,
        string ExistingDishName,
        int PlaceId,
        DateTimeOffset FutureReservationUtc);

    private sealed record PlanSummary(
        string Name,
        double ExecutionMs,
        long SharedHit,
        long SharedRead,
        List<string> Scans,
        List<string> ForbiddenSeqScans);

    private sealed record CapturedQuery(string Sql, List<NpgsqlParameter> Parameters);

    private sealed class QueryCaptureInterceptor : DbCommandInterceptor
    {
        public List<CapturedQuery> Captured { get; } = [];

        public void Clear() => Captured.Clear();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Record(DbCommand command)
        {
            if (!command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var parameters = new List<NpgsqlParameter>(command.Parameters.Count);
            foreach (DbParameter p in command.Parameters)
            {
                if (p is NpgsqlParameter np)
                {
                    parameters.Add(new NpgsqlParameter
                    {
                        ParameterName = np.ParameterName,
                        Value = np.Value ?? DBNull.Value,
                        NpgsqlDbType = np.NpgsqlDbType
                    });
                }
            }

            Captured.Add(new CapturedQuery(command.CommandText, parameters));
        }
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
}
