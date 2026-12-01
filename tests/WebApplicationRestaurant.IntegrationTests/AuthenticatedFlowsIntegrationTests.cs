using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.IntegrationTests.Fixtures;
using Xunit;

namespace WebApplicationRestaurant.IntegrationTests;

public sealed class AuthenticatedFlowsIntegrationTests
{
    [Fact]
    public async Task Login_WithValidCredentials_ReachesHomeDashboard()
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");

        var homeResponse = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, homeResponse.StatusCode);
        var html = await homeResponse.Content.ReadAsStringAsync();
        Assert.Contains("Резервація столиків", html);
    }

    [Fact]
    public async Task Login_FiveFailedAttempts_LocksOutAccountWithUkrainianMessage()
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = factory.CreateNoRedirectClient();

        string lastBody = string.Empty;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var getLogin = await client.GetAsync("/Account/Login");
            var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await getLogin.Content.ReadAsStringAsync());

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["UserName"] = "waiter1",
                ["Password"] = "WrongPass123",
                ["RememberMe"] = "false"
            });

            var postLogin = await client.PostAsync("/Account/Login", form);
            Assert.Equal(HttpStatusCode.OK, postLogin.StatusCode);
            lastBody = await postLogin.Content.ReadAsStringAsync();
        }

        Assert.Contains("заблоковано", lastBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WaiterIdorProtection_DeniesViewingAndClosingAnotherWaitersOrder()
    {
        await using var factory = new RestaurantWebApplicationFactory();

        int orderId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

            var waiter1 = await userManager.FindByNameAsync("waiter1");
            Assert.NotNull(waiter1);

            var waiter2 = new User
            {
                UserName = "waiter2",
                Email = "waiter2@restaurant.local",
                Name = "Другий",
                Surname = "Офіціант",
                EmailConfirmed = true
            };
            var createWaiter2 = await userManager.CreateAsync(waiter2, "Waiter123");
            Assert.True(createWaiter2.Succeeded);
            await userManager.AddToRoleAsync(waiter2, AppRoles.Waiter);

            var category = db.Categories.First();
            var unit = db.DishUnits.First();
            var place = new Place { Number = 42 };
            var dish = new Dish { Name = "Тест страва", Weight = 200m, Cost = 100m, CategoryId = category.Id, DishUnitId = unit.Id };
            db.AddRange(place, dish);
            await db.SaveChangesAsync();

            var order = new Order
            {
                CreateTime = DateTimeOffset.UtcNow,
                PlaceId = place.Id,
                UserId = waiter1.Id,
                Amount = 100m,
                Status = CustomerOrderStatus.Open,
                Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 100m, Status = DishPreparationStatus.Ready }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        }

        // waiter2 tries to view waiter1's order -> denied
        using var waiter2Client = await factory.CreateAuthenticatedClientAsync("waiter2", "Waiter123");
        var detailsResponse = await waiter2Client.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{orderId}");
        Assert.True(
            detailsResponse.StatusCode == HttpStatusCode.Forbidden
            || (detailsResponse.StatusCode == HttpStatusCode.Redirect
                && detailsResponse.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true));

        // waiter2 tries to POST CloseOrder with valid anti-forgery token -> denied
        var indexPage = await waiter2Client.GetAsync("/Waiter/Ordering");
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await indexPage.Content.ReadAsStringAsync());

        using var closeForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["id"] = orderId.ToString()
        });
        var closeResponse = await waiter2Client.PostAsync("/Waiter/ChangingOrderStatuses/CloseOrder", closeForm);
        Assert.True(
            closeResponse.StatusCode == HttpStatusCode.Forbidden
            || (closeResponse.StatusCode == HttpStatusCode.Redirect
                && closeResponse.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true));

        // waiter1 owns the order -> sees 200 OK
        using var waiter1Client = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var ownerDetails = await waiter1Client.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{orderId}");
        Assert.Equal(HttpStatusCode.OK, ownerDetails.StatusCode);
    }

    [Fact]
    public async Task AdminRolesCreate_GetAndPost_CreatesRoleAndHandlesValidationError()
    {
        await using var factory = new RestaurantWebApplicationFactory();
        using var client = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");

        var getCreate = await client.GetAsync("/Administration/Roles/Create");
        Assert.Equal(HttpStatusCode.OK, getCreate.StatusCode);
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await getCreate.Content.ReadAsStringAsync());

        // Regression test for legacy View(name) bug: submitting empty name returns 200 OK with validation errors instead of 500 view-not-found
        using var invalidForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Name"] = ""
        });
        var invalidPost = await client.PostAsync("/Administration/Roles/Create", invalidForm);
        Assert.Equal(HttpStatusCode.OK, invalidPost.StatusCode);

        // Valid role creation redirects to Index
        var token2 = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await invalidPost.Content.ReadAsStringAsync());
        using var validForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["Name"] = "manager"
        });
        var validPost = await client.PostAsync("/Administration/Roles/Create", validForm);
        Assert.Equal(HttpStatusCode.Redirect, validPost.StatusCode);
    }
}
