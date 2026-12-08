using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Application.Services.Scheduling;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.ViewModels;

namespace WebApplicationRestaurant.Web.Controllers;

public sealed class HomeController(
    IScheduleService scheduleService,
    IRestaurantClock clock,
    ILogger<HomeController> logger) : Controller
{
    [Authorize]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var isWaiter = User.IsInRole(AppRoles.Waiter);
        var waiterPlaces = isWaiter && User.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } userId
            ? await scheduleService.GetWaiterPlacesForDateAsync(
                userId,
                clock.Today,
                cancellationToken)
            : [];

        var model = new HomeIndexViewModel
        {
            IsAdminIS = User.IsInRole(AppRoles.AdminIS),
            IsAdminRes = User.IsInRole(AppRoles.AdminRes),
            IsWaiter = isWaiter,
            IsCooker = User.IsInRole(AppRoles.Cooker),
            WaiterTodayPlaces = waiterPlaces
        };

        return View(model);
    }

    [AllowAnonymous]
    public IActionResult Privacy() => View();

    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        var requestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
        var exceptionFeature = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();
        if (exceptionFeature is not null)
        {
            logger.UnhandledException(exceptionFeature.Error, exceptionFeature.Path, requestId);
            Activity.Current?.SetStatus(ActivityStatusCode.Error, exceptionFeature.Error.GetType().Name);
        }

        return View(new ErrorViewModel { RequestId = requestId });
    }
}
