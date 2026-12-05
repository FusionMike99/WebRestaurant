using System.Net;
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
            await Assert.That(live.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(ready.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }
    }
}
