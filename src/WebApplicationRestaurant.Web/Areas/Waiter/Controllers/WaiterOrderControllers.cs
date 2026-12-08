using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.MenuPlanning;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.Extensions;
using WebApplicationRestaurant.Web.ViewModels;

namespace WebApplicationRestaurant.Web.Areas.Waiter.Controllers;

[Area("Waiter")]
[Authorize(Policy = AppPolicies.Waiter)]
public sealed class OrderingController(
    IMenuPlanService menuPlanService,
    IOrderService orderService,
    ITableReservationService tableReservationService,
    IRestaurantClock clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var dishes = await menuPlanService.GetActiveMenuDishesAsync(clock.Today, cancellationToken);
        return View(dishes);
    }

    [HttpGet]
    public async Task<IActionResult> GoToCart(CancellationToken cancellationToken)
    {
        var items = await orderService.GetCartViewAsync(cancellationToken);
        return View("Cart", items);
    }

    [HttpPost]
    public async Task<IActionResult> AddToCart(int id, CancellationToken cancellationToken)
    {
        var result = await orderService.AddDishToCartAsync(id, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ChangeCart(int dishId, int newCount, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Некоректна кількість страви.";
            return RedirectToAction(nameof(GoToCart));
        }

        var result = await orderService.UpdateCartItemQuantityAsync(dishId, newCount, cancellationToken);
        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(GoToCart));
    }

    [HttpPost]
    public async Task<IActionResult> DeleteFromCart(int id, CancellationToken cancellationToken)
    {
        await orderService.RemoveFromCartAsync(id, cancellationToken);
        return RedirectToAction(nameof(GoToCart));
    }

    [HttpPost]
    public async Task<IActionResult> ClearCart(CancellationToken cancellationToken)
    {
        await orderService.ClearCartAsync(cancellationToken);
        return RedirectToAction(nameof(GoToCart));
    }

    [HttpGet]
    public async Task<IActionResult> GoToOrder(CancellationToken cancellationToken)
    {
        var cartItems = await orderService.GetCartViewAsync(cancellationToken);
        if (cartItems.Count == 0)
        {
            TempData["ErrorMessage"] = "Кошик порожній. Додайте страви перед оформленням замовлення.";
            return RedirectToAction(nameof(Index));
        }

        await PopulatePlacesAsync(null, cancellationToken);
        return View("Order", new OrderCheckoutViewModel
        {
            IdempotencyKey = Guid.NewGuid(),
            CartItems = cartItems
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateOrderDto model, CancellationToken cancellationToken)
    {
        var waiterUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        if (ModelState.IsValid)
        {
            var result = await orderService.CreateOrderAsync(
                model.PlaceId,
                waiterUserId,
                model.IdempotencyKey,
                cancellationToken);
            if (result.IsSuccess)
            {
                return RedirectToAction("Details", "ChangingOrderStatuses", new { area = "Waiter", id = result.Value });
            }

            if (result.Status == ResultStatus.Forbidden)
            {
                return Forbid();
            }

            ModelState.AddResultErrors(result);
        }

        await PopulatePlacesAsync(model.PlaceId, cancellationToken);
        var cartItems = await orderService.GetCartViewAsync(cancellationToken);
        return View("Order", new OrderCheckoutViewModel
        {
            IdempotencyKey = model.IdempotencyKey,
            PlaceId = model.PlaceId,
            CartItems = cartItems
        });
    }

    private async Task PopulatePlacesAsync(int? selectedPlaceId, CancellationToken cancellationToken)
    {
        var places = await tableReservationService.GetAvailablePlacesForOrderAsync(cancellationToken);
        ViewData["PlaceId"] = new SelectList(places, nameof(PlaceOptionDto.Id), nameof(PlaceOptionDto.Number), selectedPlaceId);
    }
}

[Area("Waiter")]
[Authorize(Policy = AppPolicies.Waiter)]
public sealed class ChangingOrderStatusesController(IOrderService orderService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default)
    {
        var waiterUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var model = await orderService.GetWaiterOrdersAsync(waiterUserId, page, PaginationHelper.DefaultPageSize, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var waiterUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await orderService.GetOrderDetailsForWaiterAsync(id.Value, waiterUserId, cancellationToken);
        return result.Status switch
        {
            ResultStatus.NotFound => NotFound(),
            ResultStatus.Forbidden => Forbid(),
            _ => View(result.Value)
        };
    }

    [HttpPost]
    public async Task<IActionResult> CloseOrder(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var waiterUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await orderService.CloseOrderForWaiterAsync(id.Value, waiterUserId, cancellationToken);

        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == ResultStatus.Forbidden)
        {
            return Forbid();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        var details = await orderService.GetOrderDetailsForWaiterAsync(id.Value, waiterUserId, cancellationToken);
        return details.IsSuccess ? View("Details", details.Value) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> CancelOrder(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var waiterUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await orderService.CancelOrderForWaiterAsync(id.Value, waiterUserId, cancellationToken);

        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == ResultStatus.Forbidden)
        {
            return Forbid();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        var details = await orderService.GetOrderDetailsForWaiterAsync(id.Value, waiterUserId, cancellationToken);
        return details.IsSuccess ? View("Details", details.Value) : NotFound();
    }
}
