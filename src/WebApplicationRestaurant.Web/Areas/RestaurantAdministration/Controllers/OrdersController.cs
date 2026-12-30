using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.RestaurantAdministration.Controllers;

[Area("RestaurantAdministration")]
[Authorize(Policy = AppPolicies.AdminRes)]
public sealed class OrdersController(
    IOrderService orderService,
    IUserManagementService userManagementService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        CustomerOrderStatus? status = null,
        int page = 1,
        CancellationToken cancellationToken = default)
    {
        ViewData["StatusFilter"] = status;
        var model = await orderService.GetAllOrdersAsync(status, page, PaginationHelper.DefaultPageSize, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var order = await orderService.GetOrderDetailsForAdminAsync(id.Value, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        await PopulateOtherWaitersAsync(order.WaiterUserId, cancellationToken);
        return View(order);
    }

    [HttpPost]
    public async Task<IActionResult> ReassignOrder(int? id, string? targetWaiterUserId, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var adminUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await orderService.ReassignOrderForAdminAsync(
            id.Value,
            targetWaiterUserId ?? string.Empty,
            adminUserId,
            cancellationToken);

        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Details), new { id = id.Value });
        }

        ModelState.AddResultErrors(result);
        var order = await orderService.GetOrderDetailsForAdminAsync(id.Value, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        await PopulateOtherWaitersAsync(order.WaiterUserId, cancellationToken);
        return View("Details", order);
    }

    [HttpPost]
    public async Task<IActionResult> CloseOrder(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var adminUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await orderService.CloseOrderForAdminAsync(id.Value, adminUserId, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        var order = await orderService.GetOrderDetailsForAdminAsync(id.Value, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        await PopulateOtherWaitersAsync(order.WaiterUserId, cancellationToken);
        return View("Details", order);
    }

    [HttpPost]
    public async Task<IActionResult> CancelOrder(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var adminUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await orderService.CancelOrderForAdminAsync(id.Value, adminUserId, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        var order = await orderService.GetOrderDetailsForAdminAsync(id.Value, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        await PopulateOtherWaitersAsync(order.WaiterUserId, cancellationToken);
        return View("Details", order);
    }

    private async Task PopulateOtherWaitersAsync(string currentWaiterUserId, CancellationToken cancellationToken)
    {
        var waiters = await userManagementService.GetWaitersAsync(cancellationToken);
        var others = waiters.Where(w => w.Id != currentWaiterUserId).ToList();
        ViewData["Waiters"] = new SelectList(others, nameof(WaiterOptionDto.Id), nameof(WaiterOptionDto.FullName));
    }
}
