using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.IntegrationTests.Fixtures;

namespace WebApplicationRestaurant.IntegrationTests;

[ClassDataSource<RestaurantWebApplicationFactory>(Shared = SharedType.None)]
public sealed class AuthenticatedFlowsIntegrationTests(RestaurantWebApplicationFactory factory)
{
    [Test]
    public async Task Login_WithValidCredentials_ReachesHomeDashboard()
    {
        using var client = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");

        var homeResponse = await client.GetAsync("/");
        var html = await homeResponse.Content.ReadAsStringAsync();

        using (Assert.Multiple())
        {
            await Assert.That(homeResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(html).Contains("Резервація столиків");
        }
    }

    [Test]
    public async Task Login_FiveFailedAttempts_LocksOutAccountWithoutEnumeratingLockoutState()
    {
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
            await Assert.That(postLogin.StatusCode).IsEqualTo(HttpStatusCode.OK);
            lastBody = await postLogin.Content.ReadAsStringAsync();
        }

        // Valid password must now be rejected while still returning the generic error message.
        var retryGet = await client.GetAsync("/Account/Login");
        var retryToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await retryGet.Content.ReadAsStringAsync());
        using var validForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = retryToken,
            ["UserName"] = "waiter1",
            ["Password"] = "Waiter123",
            ["RememberMe"] = "false"
        });
        var blockedLogin = await client.PostAsync("/Account/Login", validForm);
        var blockedBody = await blockedLogin.Content.ReadAsStringAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByNameAsync("waiter1");

        using (Assert.Multiple())
        {
            await Assert.That(lastBody).Contains("Неправильний логін або пароль.");
            await Assert.That(lastBody).DoesNotContain("заблоковано", StringComparison.OrdinalIgnoreCase);
            await Assert.That(blockedLogin.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(blockedBody).Contains("Неправильний логін або пароль.");
            await Assert.That(await userManager.IsLockedOutAsync(user!)).IsTrue();
        }
    }

    [Test]
    public async Task WaiterIdorProtection_DeniesViewingAndClosingAnotherWaitersOrder()
    {
        int orderId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

            var waiter1 = await userManager.FindByNameAsync("waiter1");
            await Assert.That(waiter1).IsNotNull();

            var waiter2 = new User
            {
                UserName = "waiter2",
                Email = "waiter2@restaurant.local",
                Name = "Другий",
                Surname = "Офіціант",
                EmailConfirmed = true
            };
            var createWaiter2 = await userManager.CreateAsync(waiter2, "Waiter123");
            await Assert.That(createWaiter2.Succeeded).IsTrue();
            await userManager.AddToRoleAsync(waiter2, AppRoles.Waiter);

            var category = db.Categories.First();
            var unit = db.DishUnits.First();
            var place = new Place { Number = 42 };
            var dish = new Dish { Name = "Тест страва", Weight = 200m, Cost = 100m, CategoryId = category.Id, DishUnitId = unit.Id };
            db.AddRange(place, dish);
            await db.SaveChangesAsync();

            var order = new Order
            {
                CreateTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
                PlaceId = place.Id,
                UserId = waiter1!.Id,
                Status = CustomerOrderStatus.Open,
                Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 100m, Status = DishPreparationStatus.Ready }]
            };
            order.RecalculateAmount();
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        }

        // waiter2 tries to view waiter1's order -> denied
        using var waiter2Client = await factory.CreateAuthenticatedClientAsync("waiter2", "Waiter123");
        var detailsResponse = await waiter2Client.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{orderId}");
        var detailsDenied = detailsResponse.StatusCode == HttpStatusCode.Forbidden
            || (detailsResponse.StatusCode == HttpStatusCode.Redirect
                && detailsResponse.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true);

        // waiter2 tries to POST CloseOrder with valid anti-forgery token -> denied
        var indexPage = await waiter2Client.GetAsync("/Waiter/Ordering");
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await indexPage.Content.ReadAsStringAsync());

        using var closeForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["id"] = orderId.ToString()
        });
        var closeResponse = await waiter2Client.PostAsync("/Waiter/ChangingOrderStatuses/CloseOrder", closeForm);
        var closeDenied = closeResponse.StatusCode == HttpStatusCode.Forbidden
            || (closeResponse.StatusCode == HttpStatusCode.Redirect
                && closeResponse.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true);

        // waiter1 owns the order -> sees 200 OK
        using var waiter1Client = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var ownerDetails = await waiter1Client.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{orderId}");

        using (Assert.Multiple())
        {
            await Assert.That(detailsDenied).IsTrue();
            await Assert.That(closeDenied).IsTrue();
            await Assert.That(ownerDetails.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }
    }

    [Test]
    public async Task AdminRolesCreate_GetAndPost_CreatesRoleAndHandlesValidationError()
    {
        using var client = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");

        var getCreate = await client.GetAsync("/Administration/Roles/Create");
        await Assert.That(getCreate.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await getCreate.Content.ReadAsStringAsync());

        // Regression test for legacy View(name) bug: submitting empty name returns 200 OK with validation errors instead of 500 view-not-found
        using var invalidForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Name"] = ""
        });
        var invalidPost = await client.PostAsync("/Administration/Roles/Create", invalidForm);
        await Assert.That(invalidPost.StatusCode).IsEqualTo(HttpStatusCode.OK);

        // Valid role creation redirects to Index
        var token2 = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await invalidPost.Content.ReadAsStringAsync());
        using var validForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["Name"] = "manager"
        });
        var validPost = await client.PostAsync("/Administration/Roles/Create", validForm);
        await Assert.That(validPost.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task Logout_ClearsSessionCart_PreventingCrossWaiterCartBleedOnSharedTerminal()
    {
        int dishId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var clock = scope.ServiceProvider.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();

            var waiter2 = new User
            {
                UserName = "waiter_shared",
                Email = "waiter.shared@restaurant.local",
                Name = "Спільний",
                Surname = "Офіціант",
                EmailConfirmed = true
            };
            await userManager.CreateAsync(waiter2, "Waiter123");
            await userManager.AddToRoleAsync(waiter2, AppRoles.Waiter);

            var category = db.Categories.First();
            var unit = db.DishUnits.First();
            var dish = new Dish { Name = "Карбонара", Weight = 300m, Cost = 220m, CategoryId = category.Id, DishUnitId = unit.Id };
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

        // Waiter 1 logs in, adds dish to cart, then logs out on the same HttpClient (shared browser/POS)
        using var sharedBrowserClient = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var menuHtml = await (await sharedBrowserClient.GetAsync("/Waiter/Ordering")).Content.ReadAsStringAsync();
        var addToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(menuHtml);
        using (var addForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = addToken,
            ["id"] = dishId.ToString()
        }))
        {
            var addResp = await sharedBrowserClient.PostAsync("/Waiter/Ordering/AddToCart", addForm);
            await Assert.That(addResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }

        var logoutHtml = await (await sharedBrowserClient.GetAsync("/")).Content.ReadAsStringAsync();
        var logoutToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(logoutHtml);
        using (var logoutForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = logoutToken
        }))
        {
            var logoutResp = await sharedBrowserClient.PostAsync("/Account/Logout", logoutForm);
            await Assert.That(logoutResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }

        // Waiter 2 logs in on the SAME browser client -> cart must be empty
        var loginHtml = await (await sharedBrowserClient.GetAsync("/Account/Login")).Content.ReadAsStringAsync();
        var loginToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(loginHtml);
        using (var loginForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = loginToken,
            ["UserName"] = "waiter_shared",
            ["Password"] = "Waiter123",
            ["RememberMe"] = "false"
        }))
        {
            var loginResp = await sharedBrowserClient.PostAsync("/Account/Login", loginForm);
            await Assert.That(loginResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }

        var cartHtml = await (await sharedBrowserClient.GetAsync("/Waiter/Ordering/GoToCart")).Content.ReadAsStringAsync();
        await Assert.That(cartHtml).DoesNotContain("Карбонара");
    }

    [Test]
    public async Task EditRecipe_InvalidQuantity_ReturnsValidationErrorInsteadOfSavingDefaultOne()
    {
        int dishId;
        int ingredientId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var category = db.Categories.First();
            var dishUnit = db.DishUnits.First();
            var ingUnit = db.IngredientUnits.First();
            var ingredient = new Ingredient { Name = "Пармезан", Count = 5m, DeliveryDate = new DateOnly(2026, 12, 1), IngredientUnitId = ingUnit.Id };
            var dish = new Dish { Name = "Різотто", Weight = 300m, Cost = 250m, CategoryId = category.Id, DishUnitId = dishUnit.Id };
            db.AddRange(ingredient, dish);
            await db.SaveChangesAsync();
            dishId = dish.Id;
            ingredientId = ingredient.Id;
        }

        using var adminClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var getHtml = await (await adminClient.GetAsync($"/Administration/Dishes/EditRecipe?dishId={dishId}")).Content.ReadAsStringAsync();
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["DishId"] = dishId.ToString(),
            ["Items[0].IngredientId"] = ingredientId.ToString(),
            ["Items[0].IsSelected"] = "true",
            ["Items[0].Quantity"] = "not-a-number"
        });

        var postResponse = await adminClient.PostAsync("/Administration/Dishes/EditRecipe", form);
        await Assert.That(postResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var savedCount = db.RecipeItems.Count(r => r.DishId == dishId);
            await Assert.That(savedCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task EditRecipe_HappyPath_UpdatesActiveAndPreservesExistingArchivedIngredient()
    {
        int dishId;
        int archivedIngId;
        int activeIngId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var category = db.Categories.First();
            var dishUnit = db.DishUnits.First();
            var ingUnit = db.IngredientUnits.First();
            var archivedIng = new Ingredient { Name = "Архівна приправа", Count = 1m, DeliveryDate = new DateOnly(2026, 12, 1), IngredientUnitId = ingUnit.Id, IsArchived = true };
            var activeIng = new Ingredient { Name = "Морква свіжа", Count = 5m, DeliveryDate = new DateOnly(2026, 12, 1), IngredientUnitId = ingUnit.Id };
            var dish = new Dish { Name = "Суп овочевий", Weight = 300m, Cost = 120m, CategoryId = category.Id, DishUnitId = dishUnit.Id };
            db.AddRange(archivedIng, activeIng, dish);
            await db.SaveChangesAsync();

            db.RecipeItems.Add(new RecipeItem { DishId = dish.Id, IngredientId = archivedIng.Id, Quantity = 0.01m });
            await db.SaveChangesAsync();

            dishId = dish.Id;
            archivedIngId = archivedIng.Id;
            activeIngId = activeIng.Id;
        }

        using var adminClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var getHtml = await (await adminClient.GetAsync($"/Administration/Dishes/EditRecipe?dishId={dishId}")).Content.ReadAsStringAsync();
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(getHtml);
        var versionMatch = System.Text.RegularExpressions.Regex.Match(
            getHtml,
            "name=\"Version\"[^>]*value=\"(?<val>\\d+)\"",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        await Assert.That(versionMatch.Success).IsTrue();

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["DishId"] = dishId.ToString(),
            ["Version"] = versionMatch.Groups["val"].Value,
            ["Items[0].IngredientId"] = archivedIngId.ToString(),
            ["Items[0].IsSelected"] = "true",
            ["Items[0].Quantity"] = "0.025",
            ["Items[1].IngredientId"] = activeIngId.ToString(),
            ["Items[1].IsSelected"] = "true",
            ["Items[1].Quantity"] = "0.4"
        });

        var postResponse = await adminClient.PostAsync("/Administration/Dishes/EditRecipe", form);
        await Assert.That(postResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var items = db.RecipeItems.Where(r => r.DishId == dishId).ToList();
            using (Assert.Multiple())
            {
                await Assert.That(items.Count).IsEqualTo(2);
                await Assert.That(items.Single(i => i.IngredientId == archivedIngId).Quantity).IsEqualTo(0.025m);
                await Assert.That(items.Single(i => i.IngredientId == activeIngId).Quantity).IsEqualTo(0.4m);
            }
        }
    }

    [Test]
    public async Task WaiterOrderCreate_RepeatedPostWithSameIdempotencyKey_CreatesSingleOrder()
    {
        int placeId;
        int dishId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var clock = scope.ServiceProvider.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();
            var category = db.Categories.First();
            var unit = db.DishUnits.First();
            var place = new Place { Number = 77 };
            var dish = new Dish { Name = "Вареники", Weight = 250m, Cost = 110m, CategoryId = category.Id, DishUnitId = unit.Id };
            var plan = new MenuPlan
            {
                PlanStartDate = clock.Today.AddDays(-1),
                PlanEndDate = clock.Today.AddDays(1),
                Dishes = [dish]
            };
            db.AddRange(place, dish, plan);
            await db.SaveChangesAsync();
            placeId = place.Id;
            dishId = dish.Id;
        }

        using var waiterClient = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var orderingHtml = await (await waiterClient.GetAsync("/Waiter/Ordering")).Content.ReadAsStringAsync();
        var addToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(orderingHtml);
        using (var addForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = addToken,
            ["id"] = dishId.ToString()
        }))
        {
            var addResp = await waiterClient.PostAsync("/Waiter/Ordering/AddToCart", addForm);
            await Assert.That(addResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }

        var checkoutHtml = await (await waiterClient.GetAsync("/Waiter/Ordering/GoToOrder")).Content.ReadAsStringAsync();
        var checkoutToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(checkoutHtml);
        var idempotencyMatch = System.Text.RegularExpressions.Regex.Match(
            checkoutHtml,
            "name=\"IdempotencyKey\"[^>]*value=\"([^\"]+)\"");
        await Assert.That(idempotencyMatch.Success).IsTrue();
        var idempotencyKey = Guid.Parse(idempotencyMatch.Groups[1].Value);

        using (var form1 = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = checkoutToken,
            ["IdempotencyKey"] = idempotencyKey.ToString(),
            ["PlaceId"] = placeId.ToString()
        }))
        {
            var resp1 = await waiterClient.PostAsync("/Waiter/Ordering/Create", form1);
            await Assert.That(resp1.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }

        using (var form2 = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = checkoutToken,
            ["IdempotencyKey"] = idempotencyKey.ToString(),
            ["PlaceId"] = placeId.ToString()
        }))
        {
            var resp2 = await waiterClient.PostAsync("/Waiter/Ordering/Create", form2);
            await Assert.That(resp2.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var ordersCount = db.Orders.Count(o => o.IdempotencyKey == idempotencyKey);
            await Assert.That(ordersCount).IsEqualTo(1);
        }
    }
}
