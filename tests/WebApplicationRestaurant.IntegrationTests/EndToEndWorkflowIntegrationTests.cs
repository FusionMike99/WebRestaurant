using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Infrastructure.Data;
using WebApplicationRestaurant.IntegrationTests.Fixtures;

namespace WebApplicationRestaurant.IntegrationTests;

[ClassDataSource<RestaurantWebApplicationFactory>(Shared = SharedType.None)]
public sealed class EndToEndWorkflowIntegrationTests(RestaurantWebApplicationFactory factory)
{
    [Test]
    public async Task WaiterOrderToKitchenToClose_FullLifecycle_UpdatesStatusesAndEnforcesGuards()
    {
        int placeId;
        int dishId;
        string waiterId;
        string cookerId;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var clock = scope.ServiceProvider.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();

            var waiter = await userManager.FindByNameAsync("waiter1");
            var cooker = await userManager.FindByNameAsync("cooker1");
            await Assert.That(waiter).IsNotNull();
            await Assert.That(cooker).IsNotNull();
            waiterId = waiter!.Id;
            cookerId = cooker!.Id;

            var category = await db.Categories.FirstAsync();
            var unit = await db.DishUnits.FirstAsync();
            var ingUnit = await db.IngredientUnits.FirstAsync();
            var place = new Place { Number = 5 };
            var beet = new Ingredient
            {
                Name = "Буряк",
                Count = 10.0m,
                DeliveryDate = clock.Today,
                IngredientUnitId = ingUnit.Id
            };
            var dish = new Dish
            {
                Name = "Борщ український",
                Weight = 350m,
                Cost = 120.50m,
                CategoryId = category.Id,
                DishUnitId = unit.Id,
                RecipeItems = [new RecipeItem { Ingredient = beet, Quantity = 0.25m }]
            };
            var today = clock.Today;
            var menuPlan = new MenuPlan
            {
                PlanStartDate = today.AddDays(-1),
                PlanEndDate = today.AddDays(1),
                Dishes = [dish]
            };

            db.AddRange(place, beet, dish, menuPlan);
            await db.SaveChangesAsync();
            placeId = place.Id;
            dishId = dish.Id;
        }

        // 1. Waiter adds dish to session cart, updates quantity to 2, and checks out
        using var waiterClient = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var orderingPage = await waiterClient.GetAsync("/Waiter/Ordering");
        var orderingHtml = await orderingPage.Content.ReadAsStringAsync();
        await Assert.That(orderingPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(orderingHtml).Contains("Борщ український");

        var addResponse = await PostFormAsync(waiterClient, "/Waiter/Ordering/AddToCart", orderingHtml, new()
        {
            ["id"] = dishId.ToString()
        });
        await Assert.That(addResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var cartToken = await GetAntiForgeryTokenAsync(waiterClient, "/Waiter/Ordering/GoToCart");
        var changeCartResponse = await PostWithTokenAsync(waiterClient, "/Waiter/Ordering/ChangeCart", cartToken, new()
        {
            ["dishId"] = dishId.ToString(),
            ["newCount"] = "2"
        });
        await Assert.That(changeCartResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var checkoutPage = await waiterClient.GetAsync("/Waiter/Ordering/GoToOrder");
        var checkoutHtml = await checkoutPage.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(checkoutPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(checkoutHtml).Contains("241.00");
        }

        var createResponse = await PostFormAsync(waiterClient, "/Waiter/Ordering/Create", checkoutHtml, new()
        {
            ["PlaceId"] = placeId.ToString()
        });
        await Assert.That(createResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That(createResponse.Headers.Location?.ToString())
            .Contains("/Waiter/ChangingOrderStatuses/Details/", StringComparison.OrdinalIgnoreCase);

        // Cart is cleared after order creation
        var emptyCheckoutRedirect = await waiterClient.GetAsync("/Waiter/Ordering/GoToOrder");
        await Assert.That(emptyCheckoutRedirect.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        int orderId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var order = await db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync();
            orderId = order.Id;
            var item = await Assert.That(order.Items).HasSingleItem();
            using (Assert.Multiple())
            {
                await Assert.That(order.PlaceId).IsEqualTo(placeId);
                await Assert.That(order.UserId).IsEqualTo(waiterId);
                await Assert.That(order.Status).IsEqualTo(CustomerOrderStatus.Open);
                await Assert.That(order.Amount).IsEqualTo(241.00m);
                await Assert.That(order.FinishTime).IsNull();
                await Assert.That(item.Count).IsEqualTo(2);
                await Assert.That(item.UnitPrice).IsEqualTo(120.50m);
                await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Awaiting);
                await Assert.That(item.CookerUserId).IsNull();
            }
        }

        // 2. Guards: waiter blocked from kitchen endpoint; premature order close rejected
        var waiterToken = await GetAntiForgeryTokenAsync(waiterClient, $"/Waiter/ChangingOrderStatuses/Details/{orderId}");
        var waiterKitchenAttempt = await PostWithTokenAsync(waiterClient, "/Cooker/ChangingDishStatuses/ChangeStatus", waiterToken, new()
        {
            ["orderId"] = orderId.ToString(),
            ["dishId"] = dishId.ToString(),
            ["targetStatus"] = nameof(DishPreparationStatus.Accepted)
        });
        await AssertAccessDeniedAsync(waiterKitchenAttempt);

        var prematureClose = await PostWithTokenAsync(waiterClient, "/Waiter/ChangingOrderStatuses/CloseOrder", waiterToken, new()
        {
            ["id"] = orderId.ToString()
        });
        var prematureHtml = await prematureClose.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(prematureClose.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(prematureHtml).Contains("Не приготовлені всі страви.");
        }

        // 3. Cooker tests invalid Awaiting->Ready skip, then valid Awaiting->Accepted->Ready transitions
        using var cookerClient = await factory.CreateAuthenticatedClientAsync("cooker1", "Cooker123");
        var kitchenPage = await cookerClient.GetAsync("/Cooker/ChangingDishStatuses");
        var kitchenHtml = await kitchenPage.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(kitchenPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(kitchenHtml).Contains("Борщ український");
        }

        var invalidSkip = await PostFormAsync(cookerClient, "/Cooker/ChangingDishStatuses/ChangeStatus", kitchenHtml, new()
        {
            ["orderId"] = orderId.ToString(),
            ["dishId"] = dishId.ToString(),
            ["targetStatus"] = nameof(DishPreparationStatus.Ready)
        });
        await Assert.That(invalidSkip.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var item = await db.OrderItems.AsNoTracking().SingleAsync(i => i.OrderId == orderId && i.DishId == dishId);
            await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Awaiting);
        }

        var acceptToken = await GetAntiForgeryTokenAsync(cookerClient, "/Cooker/ChangingDishStatuses");

        // Cooker can inspect the dish recipe before cooking
        var recipeResponse = await cookerClient.GetAsync($"/Cooker/ChangingDishStatuses/Recipe/{dishId}");
        var recipeHtml = await recipeResponse.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(recipeResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(recipeHtml).Contains("Буряк");
        }

        var acceptResponse = await PostWithTokenAsync(cookerClient, "/Cooker/ChangingDishStatuses/ChangeStatus", acceptToken, new()
        {
            ["orderId"] = orderId.ToString(),
            ["dishId"] = dishId.ToString(),
            ["targetStatus"] = nameof(DishPreparationStatus.Accepted)
        });
        await Assert.That(acceptResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // Verify ingredient stock was atomically deducted on Accepted: 10.0 - (0.25 * 2) = 9.5
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var beetStock = await db.Ingredients.AsNoTracking().SingleAsync(i => i.Name == "Буряк");
            await Assert.That(beetStock.Count).IsEqualTo(9.5m);
        }

        var readyToken = await GetAntiForgeryTokenAsync(cookerClient, "/Cooker/ChangingDishStatuses");
        var readyResponse = await PostWithTokenAsync(cookerClient, "/Cooker/ChangingDishStatuses/ChangeStatus", readyToken, new()
        {
            ["orderId"] = orderId.ToString(),
            ["dishId"] = dishId.ToString(),
            ["targetStatus"] = nameof(DishPreparationStatus.Ready)
        });
        await Assert.That(readyResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var kitchenAfterReady = await (await cookerClient.GetAsync("/Cooker/ChangingDishStatuses")).Content.ReadAsStringAsync();
        await Assert.That(kitchenAfterReady).DoesNotContain("Борщ український");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var item = await db.OrderItems.AsNoTracking().SingleAsync(i => i.OrderId == orderId && i.DishId == dishId);
            using (Assert.Multiple())
            {
                await Assert.That(item.Status).IsEqualTo(DishPreparationStatus.Ready);
                await Assert.That(item.CookerUserId).IsEqualTo(cookerId);
            }
        }

        // 4. Waiter closes the completed order
        var detailsPage = await waiterClient.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{orderId}");
        var detailsHtml = await detailsPage.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(detailsPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(detailsHtml).Contains("Готово");
        }

        var closeResponse = await PostFormAsync(waiterClient, "/Waiter/ChangingOrderStatuses/CloseOrder", detailsHtml, new()
        {
            ["id"] = orderId.ToString()
        });
        await Assert.That(closeResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var closedOrder = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
            using (Assert.Multiple())
            {
                await Assert.That(closedOrder.Status).IsEqualTo(CustomerOrderStatus.Closed);
                await Assert.That(closedOrder.FinishTime).IsNotNull();
            }
        }
    }

    [Test]
    public async Task CookerProcurementToAdminClose_FullLifecycle_ReplenishesStockOnceAndEnforcesRoleSplit()
    {
        int ingredientId;
        string cookerId;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var cooker = await userManager.FindByNameAsync("cooker1");
            await Assert.That(cooker).IsNotNull();
            cookerId = cooker!.Id;

            var unit = await db.IngredientUnits.FirstAsync();
            var ingredient = new Ingredient
            {
                Name = "Борошно пшеничне",
                Count = 5.0m,
                DeliveryDate = new DateOnly(2025, 1, 10),
                IngredientUnitId = unit.Id
            };
            db.Ingredients.Add(ingredient);
            await db.SaveChangesAsync();
            ingredientId = ingredient.Id;
        }

        // 1. Cooker adds ingredient, updates decimal quantity to 2.5, submits order
        using var cookerClient = await factory.CreateAuthenticatedClientAsync("cooker1", "Cooker123");
        var listPage = await cookerClient.GetAsync("/Cooker/OrderingIngredients");
        var listHtml = await listPage.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(listPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(listHtml).Contains("Борошно пшеничне");
        }

        var addResponse = await PostFormAsync(cookerClient, "/Cooker/OrderingIngredients/AddToCart", listHtml, new()
        {
            ["id"] = ingredientId.ToString()
        });
        await Assert.That(addResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var cartToken = await GetAntiForgeryTokenAsync(cookerClient, "/Cooker/OrderingIngredients/GoToCart");
        var updateQtyResponse = await PostWithTokenAsync(cookerClient, "/Cooker/OrderingIngredients/ChangeCart", cartToken, new()
        {
            ["ingredientId"] = ingredientId.ToString(),
            ["newCount"] = "2.5"
        });
        await Assert.That(updateQtyResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var checkoutPage = await cookerClient.GetAsync("/Cooker/OrderingIngredients/GoToOrder");
        var checkoutHtml = await checkoutPage.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(checkoutPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(checkoutHtml).Contains("2.5");
        }

        var orderClock = factory.Services.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();
        var targetOrderDate = orderClock.Today.AddDays(3);
        var createResponse = await PostFormAsync(cookerClient, "/Cooker/OrderingIngredients/Create", checkoutHtml, new()
        {
            ["OrderDate"] = targetOrderDate.ToString("yyyy-MM-dd")
        });
        await Assert.That(createResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // Cart cleared after creation
        var emptyCartRedirect = await cookerClient.GetAsync("/Cooker/OrderingIngredients/GoToOrder");
        await Assert.That(emptyCartRedirect.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        int orderId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var order = await db.OrderIngredients.AsNoTracking().Include(o => o.Items).SingleAsync();
            var stockBeforeClose = await db.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredientId);
            orderId = order.Id;
            var line = await Assert.That(order.Items).HasSingleItem();

            using (Assert.Multiple())
            {
                await Assert.That(order.Status).IsEqualTo(IngredientOrderStatus.Open);
                await Assert.That(order.UserId).IsEqualTo(cookerId);
                await Assert.That(order.OrderDate).IsEqualTo(targetOrderDate);
                await Assert.That(line.IngredientId).IsEqualTo(ingredientId);
                await Assert.That(line.Count).IsEqualTo(2.5m);
                await Assert.That(stockBeforeClose.Count).IsEqualTo(5.0m);
            }
        }

        // 2. Role split guard: cooker cannot close procurement orders
        var cookerToken = await GetAntiForgeryTokenAsync(cookerClient, "/Cooker/OrderingIngredients");
        var cookerCloseAttempt = await PostWithTokenAsync(
            cookerClient,
            $"/Administration/ChangingOrderIngredientsStatuses/CloseOrder/{orderId}",
            cookerToken,
            []);
        await AssertAccessDeniedAsync(cookerCloseAttempt);

        // 3. AdminIS views details and closes the order, atomically replenishing stock
        using var adminClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var detailsPage = await adminClient.GetAsync($"/Administration/ChangingOrderIngredientsStatuses/Details/{orderId}");
        var detailsHtml = await detailsPage.Content.ReadAsStringAsync();
        using (Assert.Multiple())
        {
            await Assert.That(detailsPage.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(detailsHtml).Contains("Борошно пшеничне");
            await Assert.That(detailsHtml).Contains("Відкрито");
        }

        var clock = factory.Services.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();
        var beforeDate = clock.Today;
        var closeResponse = await PostFormAsync(
            adminClient,
            $"/Administration/ChangingOrderIngredientsStatuses/CloseOrder/{orderId}",
            detailsHtml,
            []);
        var afterDate = clock.Today;
        await Assert.That(closeResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var closedOrder = await db.OrderIngredients.AsNoTracking().SingleAsync(o => o.Id == orderId);
            var replenished = await db.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredientId);

            using (Assert.Multiple())
            {
                await Assert.That(closedOrder.Status).IsEqualTo(IngredientOrderStatus.Closed);
                await Assert.That(replenished.Count).IsEqualTo(7.5m);
                await Assert.That(replenished.DeliveryDate >= beforeDate && replenished.DeliveryDate <= afterDate).IsTrue();
            }
        }

        // 4. Double-close idempotency guard: second close redirects to Details and does not double-replenish
        var retryToken = await GetAntiForgeryTokenAsync(adminClient, $"/Administration/ChangingOrderIngredientsStatuses/Details/{orderId}");
        var secondClose = await PostWithTokenAsync(
            adminClient,
            $"/Administration/ChangingOrderIngredientsStatuses/CloseOrder/{orderId}",
            retryToken,
            []);
        using (Assert.Multiple())
        {
            await Assert.That(secondClose.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
            await Assert.That(secondClose.Headers.Location?.ToString())
                .Contains($"/Administration/ChangingOrderIngredientsStatuses/Details/{orderId}", StringComparison.OrdinalIgnoreCase);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var stockAfterSecondClose = await db.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredientId);
            await Assert.That(stockAfterSecondClose.Count).IsEqualTo(7.5m);
        }
    }

    [Test]
    public async Task AdminUserProvisioningAndPasswordReset_FullLifecycle_EnforcesRolesAndSwitchesCredentials()
    {
        // 1. AdminIS creates a new user with distinct UserName and Email, then assigns Waiter role
        using var adminClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var createToken = await GetAntiForgeryTokenAsync(adminClient, "/Administration/Users/Create");

        var createUserResponse = await PostWithTokenAsync(adminClient, "/Administration/Users/Create", createToken, new()
        {
            ["UserName"] = "new_waiter",
            ["Email"] = "new.waiter@restaurant.local",
            ["Password"] = "InitPass1",
            ["Name"] = "Іван",
            ["Surname"] = "Тестовий"
        });
        await Assert.That(createUserResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        string newUserId;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var createdUser = await userManager.FindByNameAsync("new_waiter");
            await Assert.That(createdUser).IsNotNull();
            await Assert.That(createdUser!.Email).IsEqualTo("new.waiter@restaurant.local");
            newUserId = createdUser.Id;
        }

        var editRolesToken = await GetAntiForgeryTokenAsync(adminClient, $"/Administration/Roles/Edit?userId={newUserId}");
        var assignRoleResponse = await PostWithTokenAsync(adminClient, "/Administration/Roles/Edit", editRolesToken, new()
        {
            ["userId"] = newUserId,
            ["selectedRoles"] = AppRoles.Waiter
        });
        await Assert.That(assignRoleResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // 2. New user logs in with initial password and receives Waiter RBAC only
        using (var newUserClient = await factory.CreateAuthenticatedClientAsync("new_waiter", "InitPass1"))
        {
            var allowed = await newUserClient.GetAsync("/Waiter/BookingTables");
            var forbidden = await newUserClient.GetAsync("/Administration/Users");

            await Assert.That(allowed.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await AssertAccessDeniedAsync(forbidden);
        }

        // 3. AdminIS resets user's password
        var resetToken = await GetAntiForgeryTokenAsync(adminClient, $"/Administration/Users/ChangePassword/{newUserId}");
        var resetResponse = await PostWithTokenAsync(adminClient, "/Administration/Users/ChangePassword", resetToken, new()
        {
            ["Id"] = newUserId,
            ["UserName"] = "new_waiter",
            ["NewPassword"] = "NewPass22",
            ["ConfirmPassword"] = "NewPass22"
        });
        await Assert.That(resetResponse.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // 4. Old password is rejected; new password succeeds
        using (var oldPassClient = factory.CreateNoRedirectClient())
        {
            var loginToken = await GetAntiForgeryTokenAsync(oldPassClient, "/Account/Login");
            var oldLoginResponse = await PostWithTokenAsync(oldPassClient, "/Account/Login", loginToken, new()
            {
                ["UserName"] = "new_waiter",
                ["Password"] = "InitPass1",
                ["RememberMe"] = "false"
            });
            var oldLoginHtml = await oldLoginResponse.Content.ReadAsStringAsync();

            using (Assert.Multiple())
            {
                await Assert.That(oldLoginResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);
                await Assert.That(oldLoginHtml).Contains("Неправильний логін або пароль.");
            }
        }

        using var newPassClient = await factory.CreateAuthenticatedClientAsync("new_waiter", "NewPass22");
        var homeResponse = await newPassClient.GetAsync("/");
        await Assert.That(homeResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    private static async Task<string> GetAntiForgeryTokenAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        return RestaurantWebApplicationFactory.ExtractAntiForgeryToken(html);
    }

    private static Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string url,
        string htmlWithToken,
        Dictionary<string, string> fields)
    {
        var token = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(htmlWithToken);
        return PostWithTokenAsync(client, url, token, fields);
    }

    private static async Task<HttpResponseMessage> PostWithTokenAsync(
        HttpClient client,
        string url,
        string antiForgeryToken,
        Dictionary<string, string> fields)
    {
        var payload = new Dictionary<string, string>(fields)
        {
            ["__RequestVerificationToken"] = antiForgeryToken
        };
        using var content = new FormUrlEncodedContent(payload);
        return await client.PostAsync(url, content);
    }

    private static async Task AssertAccessDeniedAsync(HttpResponseMessage response)
    {
        var isDenied = response.StatusCode == HttpStatusCode.Forbidden
            || (response.StatusCode == HttpStatusCode.Redirect
                && response.Headers.Location?.ToString().Contains("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) == true);

        await Assert.That(isDenied)
            .IsTrue()
            .Because($"Expected Forbidden or redirect to AccessDenied, got {(int)response.StatusCode} ({response.Headers.Location}).");
    }

    [Test]
    public async Task WaiterShiftHandover_And_AdminResOrderManagement_WorkEndToEnd()
    {
        int order1Id;
        int order2Id;
        string waiter2Id;
        string waiter1Id;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var clock = scope.ServiceProvider.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();

            var waiter1 = (await userManager.FindByNameAsync("waiter1"))!;
            waiter1Id = waiter1.Id;
            var waiter2 = new User
            {
                UserName = "waiter_handover",
                Email = "waiter_handover@restaurant.local",
                Name = "Нова",
                Surname = "Зміна",
                EmailConfirmed = true
            };
            await Assert.That((await userManager.CreateAsync(waiter2, "Waiter123")).Succeeded).IsTrue();
            await userManager.AddToRoleAsync(waiter2, AppRoles.Waiter);
            waiter2Id = waiter2.Id;

            var category = await db.Categories.FirstAsync();
            var unit = await db.DishUnits.FirstAsync();
            var place = new Place { Number = 77 };
            var dish = new Dish { Name = "Салат Цезар", Weight = 200m, Cost = 150m, CategoryId = category.Id, DishUnitId = unit.Id };
            db.AddRange(place, dish);
            await db.SaveChangesAsync();

            var order1 = new Order
            {
                CreateTime = clock.UtcNow,
                PlaceId = place.Id,
                UserId = waiter1Id,
                Status = CustomerOrderStatus.Open,
                Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 150m, Status = DishPreparationStatus.Ready }]
            };
            order1.RecalculateAmount();
            var order2 = new Order
            {
                CreateTime = clock.UtcNow,
                PlaceId = place.Id,
                UserId = waiter1Id,
                Status = CustomerOrderStatus.Open,
                Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 150m, Status = DishPreparationStatus.Awaiting }]
            };
            order2.RecalculateAmount();
            db.AddRange(order1, order2);
            await db.SaveChangesAsync();
            order1Id = order1.Id;
            order2Id = order2.Id;
        }

        // Waiter 1 hands order1 to waiter2
        using var waiter1Client = await factory.CreateAuthenticatedClientAsync("waiter1", "Waiter123");
        var handoverToken = await GetAntiForgeryTokenAsync(waiter1Client, $"/Waiter/ChangingOrderStatuses/Details/{order1Id}");
        var handoverResp = await PostWithTokenAsync(waiter1Client, $"/Waiter/ChangingOrderStatuses/ReassignOrder/{order1Id}", handoverToken, new()
        {
            ["targetWaiterUserId"] = waiter2Id
        });
        await Assert.That(handoverResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // Waiter 1 is now denied access to order1
        await AssertAccessDeniedAsync(await waiter1Client.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{order1Id}"));

        // Waiter 2 can view and close order1
        using var waiter2Client = await factory.CreateAuthenticatedClientAsync("waiter_handover", "Waiter123");
        var waiter2Details = await waiter2Client.GetAsync($"/Waiter/ChangingOrderStatuses/Details/{order1Id}");
        await Assert.That(waiter2Details.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var closeToken = RestaurantWebApplicationFactory.ExtractAntiForgeryToken(await waiter2Details.Content.ReadAsStringAsync());
        var closeResp = await PostWithTokenAsync(waiter2Client, $"/Waiter/ChangingOrderStatuses/CloseOrder/{order1Id}", closeToken, []);
        await Assert.That(closeResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // adminRes views /RestaurantAdministration/Orders, reassigns order2 to waiter2, then cancels order2
        using var adminResClient = await factory.CreateAuthenticatedClientAsync("adminRes1", "Admin123");
        var ordersIndex = await adminResClient.GetAsync("/RestaurantAdministration/Orders?status=Open");
        await Assert.That(ordersIndex.StatusCode).IsEqualTo(HttpStatusCode.OK);

        var adminDetailsToken = await GetAntiForgeryTokenAsync(adminResClient, $"/RestaurantAdministration/Orders/Details/{order2Id}");
        var reassignResp = await PostWithTokenAsync(adminResClient, $"/RestaurantAdministration/Orders/ReassignOrder/{order2Id}", adminDetailsToken, new()
        {
            ["targetWaiterUserId"] = waiter2Id
        });
        await Assert.That(reassignResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        var cancelToken = await GetAntiForgeryTokenAsync(adminResClient, $"/RestaurantAdministration/Orders/Details/{order2Id}");
        var cancelResp = await PostWithTokenAsync(adminResClient, $"/RestaurantAdministration/Orders/CancelOrder/{order2Id}", cancelToken, []);
        await Assert.That(cancelResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var persisted1 = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == order1Id);
            var persisted2 = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == order2Id);
            using (Assert.Multiple())
            {
                await Assert.That(persisted1.Status).IsEqualTo(CustomerOrderStatus.Closed);
                await Assert.That(persisted1.UserId).IsEqualTo(waiter2Id);
                await Assert.That(persisted2.Status).IsEqualTo(CustomerOrderStatus.Cancelled);
                await Assert.That(persisted2.UserId).IsEqualTo(waiter2Id);
            }
        }
    }

    [Test]
    public async Task AdminDeactivation_ImmediatelyRevokesActiveCookie_AndBlocksFutureLogin()
    {
        string targetUserId;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var target = new User
            {
                UserName = "waiter_revoke",
                Email = "waiter_revoke@restaurant.local",
                Name = "Тест",
                Surname = "Відкликання",
                EmailConfirmed = true
            };
            await Assert.That((await userManager.CreateAsync(target, "Waiter123")).Succeeded).IsTrue();
            await userManager.AddToRoleAsync(target, AppRoles.Waiter);
            targetUserId = target.Id;
        }

        using var targetClient = await factory.CreateAuthenticatedClientAsync("waiter_revoke", "Waiter123");
        var beforeDeactivate = await targetClient.GetAsync("/Waiter/Ordering");
        await Assert.That(beforeDeactivate.StatusCode).IsEqualTo(HttpStatusCode.OK);

        using var adminClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var usersToken = await GetAntiForgeryTokenAsync(adminClient, "/Administration/Users");
        var deactivateResp = await PostWithTokenAsync(adminClient, $"/Administration/Users/Deactivate/{targetUserId}", usersToken, []);
        await Assert.That(deactivateResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        // Existing cookie must be rejected immediately on the very next request
        var afterDeactivate = await targetClient.GetAsync("/Waiter/Ordering");
        await Assert.That(afterDeactivate.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That(afterDeactivate.Headers.Location?.ToString())
            .Contains("/Account/Login", StringComparison.OrdinalIgnoreCase);

        // Subsequent login must fail
        using var freshClient = factory.CreateNoRedirectClient();
        var loginToken = await GetAntiForgeryTokenAsync(freshClient, "/Account/Login");
        var loginResp = await PostWithTokenAsync(freshClient, "/Account/Login", loginToken, new()
        {
            ["UserName"] = "waiter_revoke",
            ["Password"] = "Waiter123",
            ["RememberMe"] = "false"
        });
        await Assert.That(loginResp.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task AdminCancelsIngredientOrder_SetsCancelledWithoutChangingStock()
    {
        int orderId;
        int ingredientId;
        decimal initialStock = 12.5m;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var clock = scope.ServiceProvider.GetRequiredService<WebApplicationRestaurant.Application.Common.IRestaurantClock>();
            var cooker = (await userManager.FindByNameAsync("cooker1"))!;
            var unit = await db.IngredientUnits.FirstAsync();
            var ingredient = new Ingredient
            {
                Name = "Скасування тест",
                Count = initialStock,
                DeliveryDate = clock.Today,
                IngredientUnitId = unit.Id
            };
            db.Ingredients.Add(ingredient);
            await db.SaveChangesAsync();
            ingredientId = ingredient.Id;

            var order = new OrderIngredients
            {
                CreateDate = clock.UtcNow,
                OrderDate = clock.Today.AddDays(1),
                Status = IngredientOrderStatus.Open,
                UserId = cooker.Id,
                Items = [new OrderIngredientsItem { IngredientId = ingredient.Id, Count = 5m }]
            };
            db.OrderIngredients.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        }

        using var adminClient = await factory.CreateAuthenticatedClientAsync("adminIS1", "Admin123");
        var token = await GetAntiForgeryTokenAsync(adminClient, $"/Administration/ChangingOrderIngredientsStatuses/Details/{orderId}");
        var cancelResp = await PostWithTokenAsync(adminClient, $"/Administration/ChangingOrderIngredientsStatuses/CancelOrder/{orderId}", token, []);
        await Assert.That(cancelResp.StatusCode).IsEqualTo(HttpStatusCode.Redirect);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationContext>();
            var order = await db.OrderIngredients.AsNoTracking().SingleAsync(o => o.Id == orderId);
            var ingredient = await db.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredientId);
            using (Assert.Multiple())
            {
                await Assert.That(order.Status).IsEqualTo(IngredientOrderStatus.Cancelled);
                await Assert.That(ingredient.Count).IsEqualTo(initialStock);
            }
        }
    }
}
