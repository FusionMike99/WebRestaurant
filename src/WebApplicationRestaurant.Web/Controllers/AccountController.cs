using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Web.ViewModels;

namespace WebApplicationRestaurant.Web.Controllers;

public sealed class AccountController(
    SignInManager<User> signInManager,
    UserManager<User> userManager,
    ISessionCartStore cartStore,
    ILogger<AccountController> logger) : Controller
{
    private static readonly User DummyUser = new() { UserName = "timing-equalizer" };
    private static readonly string DummyPasswordHash =
        new PasswordHasher<User>().HashPassword(DummyUser, "TimingEqualizer!1");

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null) =>
        View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await userManager.FindByNameAsync(model.UserName);
        Microsoft.AspNetCore.Identity.SignInResult result;
        if (user is null || !user.IsActive)
        {
            // Equalize password-verification timing to prevent username enumeration side channels.
            userManager.PasswordHasher.VerifyHashedPassword(DummyUser, DummyPasswordHash, model.Password);
            result = Microsoft.AspNetCore.Identity.SignInResult.Failed;
        }
        else
        {
            result = await signInManager.PasswordSignInAsync(
                user,
                model.Password,
                model.RememberMe,
                lockoutOnFailure: true);
        }

        if (result.Succeeded)
        {
            await HttpContext.Session.LoadAsync(cancellationToken);
            HttpContext.Session.Clear();
            await HttpContext.Session.CommitAsync(cancellationToken);
            Response.Cookies.Delete(".WebRestaurant.Session");

            await cartStore.ClearForUserAsync(user!.Id, CartService.CustomerOrderCartKey, cancellationToken);
            await cartStore.ClearForUserAsync(user.Id, CartService.IngredientOrderCartKey, cancellationToken);

            logger.UserLoginSucceeded(user.Id);
            RestaurantTelemetry.AuthLogins.Add(1, new KeyValuePair<string, object?>("outcome", "succeeded"));

            if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
            {
                return Redirect(model.ReturnUrl);
            }

            return RedirectToAction("Index", "Home");
        }

        logger.UserLoginFailed(result.IsLockedOut, result.IsNotAllowed);
        RestaurantTelemetry.AuthLogins.Add(1, new KeyValuePair<string, object?>("outcome", result.IsLockedOut ? "locked_out" : "failed"));

        ModelState.AddModelError(string.Empty, "Неправильний логін або пароль.");
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        await HttpContext.Session.LoadAsync(cancellationToken);
        HttpContext.Session.Clear();
        await HttpContext.Session.CommitAsync(cancellationToken);
        Response.Cookies.Delete(".WebRestaurant.Session");

        if (!string.Equals(userId, "unknown", StringComparison.Ordinal))
        {
            await cartStore.ClearForUserAsync(userId, CartService.CustomerOrderCartKey, cancellationToken);
            await cartStore.ClearForUserAsync(userId, CartService.IngredientOrderCartKey, cancellationToken);
        }

        await signInManager.SignOutAsync();
        logger.UserLoggedOut(userId);
        return RedirectToAction("Login", "Account");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied() => View();
}
