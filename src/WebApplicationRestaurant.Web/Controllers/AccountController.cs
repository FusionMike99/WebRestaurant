using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Web.ViewModels;

namespace WebApplicationRestaurant.Web.Controllers;

public sealed class AccountController(
    SignInManager<User> signInManager,
    UserManager<User> userManager,
    ILogger<AccountController> logger) : Controller
{
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null) =>
        View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await signInManager.PasswordSignInAsync(
            model.UserName,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            HttpContext.Session.Clear();
            var user = await userManager.FindByNameAsync(model.UserName);
            logger.UserLoginSucceeded(user?.Id ?? "unknown");
            RestaurantTelemetry.AuthLogins.Add(1, new KeyValuePair<string, object?>("outcome", "succeeded"));

            if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
            {
                return Redirect(model.ReturnUrl);
            }

            return RedirectToAction("Index", "Home");
        }

        logger.UserLoginFailed(result.IsLockedOut, result.IsNotAllowed);
        RestaurantTelemetry.AuthLogins.Add(1, new KeyValuePair<string, object?>("outcome", result.IsLockedOut ? "locked_out" : "failed"));

        ModelState.AddModelError(
            string.Empty,
            result.IsLockedOut
                ? "Обліковий запис тимчасово заблоковано через багаторазові невдалі спроби входу. Спробуйте пізніше."
                : "Неправильний логін або пароль.");

        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        HttpContext.Session.Clear();
        await signInManager.SignOutAsync();
        logger.UserLoggedOut(userId);
        return RedirectToAction("Login", "Account");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied() => View();
}
