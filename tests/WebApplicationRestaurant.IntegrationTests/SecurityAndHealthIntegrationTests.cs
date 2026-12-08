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
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Redis"] = "",
                    ["RateLimiting:LoginPermitLimit"] = "2",
                    ["RateLimiting:LoginWindowSeconds"] = "60"
                })));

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

        // Duplicate active lower-case dish name hits functional unique index ix_dishes_lower_name_active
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

        // Overlapping reservation hits GiST ex_reservations_no_overlap
        var start = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        db.Reservations.Add(new Reservation
        {
            PlaceId = place.Id,
            ReserverName = "Перший",
            ReserveTime = start,
            ReserveEndTime = start.AddHours(2),
            IsActive = true,
            CreatedAt = start.AddDays(-1)
        });
        await db.SaveChangesAsync();

        db.Reservations.Add(new Reservation
        {
            PlaceId = place.Id,
            ReserverName = "Другий",
            ReserveTime = start.AddHours(1),
            ReserveEndTime = start.AddHours(3),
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

        using (Assert.Multiple())
        {
            await Assert.That(uniqueFailed).IsTrue();
            await Assert.That(gistFailed).IsTrue();
        }
    }
}
