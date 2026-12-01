using System.Net;
using WebApplicationRestaurant.IntegrationTests.Fixtures;
using Xunit;

namespace WebApplicationRestaurant.IntegrationTests;

public sealed class SecurityAndHealthIntegrationTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/Administration/Users")]
    [InlineData("/Administration/Roles")]
    [InlineData("/Administration/Categories")]
    [InlineData("/Administration/Dishes")]
    [InlineData("/Administration/Ingredients")]
    [InlineData("/Administration/ChangingOrderIngredientsStatuses")]
    [InlineData("/RestaurantAdministration/MenuPlans")]
    [InlineData("/RestaurantAdministration/Schedules")]
    [InlineData("/Waiter/BookingTables")]
    [InlineData("/Waiter/Ordering")]
    [InlineData("/Waiter/ChangingOrderStatuses")]
    [InlineData("/Cooker/ChangingDishStatuses")]
    [InlineData("/Cooker/OrderingIngredients")]
    public async Task AnonymousRequests_ToProtectedEndpoints_RedirectToLogin(string url)
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = factory.CreateNoRedirectClient();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("waiter1", "Waiter123", "/Administration/Users")]
    [InlineData("waiter1", "Waiter123", "/RestaurantAdministration/MenuPlans")]
    [InlineData("waiter1", "Waiter123", "/Cooker/ChangingDishStatuses")]
    [InlineData("cooker1", "Cooker123", "/Administration/Categories")]
    [InlineData("cooker1", "Cooker123", "/Waiter/Ordering")]
    [InlineData("adminRes1", "Admin123", "/Administration/Users")]
    [InlineData("adminIS1", "Admin123", "/RestaurantAdministration/Schedules")]
    public async Task CrossRoleAccess_IsDenied(string userName, string password, string forbiddenUrl)
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        var response = await client.GetAsync(forbiddenUrl);

        Assert.True(
            response.StatusCode == HttpStatusCode.Forbidden
            || (response.StatusCode == HttpStatusCode.Redirect
                && response.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true),
            $"Expected Forbidden or redirect to AccessDenied, got {(int)response.StatusCode} ({response.Headers.Location}).");
    }

    [Theory]
    [InlineData("adminIS1", "Admin123", "/Administration/Users")]
    [InlineData("adminIS1", "Admin123", "/Administration/Categories")]
    [InlineData("adminIS1", "Admin123", "/Administration/Dishes")]
    [InlineData("adminIS1", "Admin123", "/Administration/Roles")]
    [InlineData("adminRes1", "Admin123", "/RestaurantAdministration/MenuPlans")]
    [InlineData("adminRes1", "Admin123", "/RestaurantAdministration/Schedules")]
    [InlineData("waiter1", "Waiter123", "/Waiter/BookingTables")]
    [InlineData("waiter1", "Waiter123", "/Waiter/Ordering")]
    [InlineData("waiter1", "Waiter123", "/Waiter/ChangingOrderStatuses")]
    [InlineData("cooker1", "Cooker123", "/Cooker/ChangingDishStatuses")]
    [InlineData("cooker1", "Cooker123", "/Cooker/OrderingIngredients")]
    public async Task AuthorizedRoleAccess_ReturnsOk(string userName, string password, string allowedUrl)
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        var response = await client.GetAsync(allowedUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("adminIS1", "Admin123", "/Account/Logout")]
    [InlineData("adminIS1", "Admin123", "/Administration/Categories/Create")]
    [InlineData("waiter1", "Waiter123", "/Waiter/Ordering/AddToCart")]
    [InlineData("cooker1", "Cooker123", "/Cooker/ChangingDishStatuses/ChangeStatus")]
    public async Task PostWithoutAntiForgeryToken_ReturnsBadRequest(string userName, string password, string url)
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Name"] = "Test" });
        var response = await client.PostAsync(url, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("adminIS1", "Admin123", "/Account/Logout")]
    [InlineData("adminIS1", "Admin123", "/Administration/ChangingOrderIngredientsStatuses/CloseOrder/1")]
    [InlineData("waiter1", "Waiter123", "/Waiter/Ordering/ClearCart")]
    [InlineData("cooker1", "Cooker123", "/Cooker/ChangingDishStatuses/ChangeStatus")]
    public async Task GetRequests_ToStateChangingActions_AreRejected(string userName, string password, string url)
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = await factory.CreateAuthenticatedClientAsync(userName, password);

        var response = await client.GetAsync(url);

        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            $"Expected 404 or 405 for GET {url}, got {(int)response.StatusCode}.");
    }

    [Fact]
    public async Task Responses_IncludeSecurityHeaders_AndHealthEndpointsReturnOkAnonymously()
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = factory.CreateNoRedirectClient();

        var loginResponse = await client.GetAsync("/Account/Login");
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        Assert.Equal("nosniff", loginResponse.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", loginResponse.Headers.GetValues("X-Frame-Options").Single());
        Assert.True(loginResponse.Headers.Contains("Referrer-Policy"));
        Assert.True(loginResponse.Headers.Contains("Content-Security-Policy"));

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }
}
