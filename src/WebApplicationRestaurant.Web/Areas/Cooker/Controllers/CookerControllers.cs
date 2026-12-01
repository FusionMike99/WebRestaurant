using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Web.Extensions;
using WebApplicationRestaurant.Web.ViewModels;

namespace WebApplicationRestaurant.Web.Areas.Cooker.Controllers;

[Area("Cooker")]
[Authorize(Policy = AppPolicies.Cooker)]
public sealed class ChangingDishStatusesController(IKitchenService kitchenService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await kitchenService.GetPendingDishesAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpPost]
    public async Task<IActionResult> ChangeStatus(
        int orderId,
        int dishId,
        DishPreparationStatus targetStatus,
        CancellationToken cancellationToken)
    {
        var cookerUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var result = await kitchenService.TransitionDishStatusAsync(orderId, dishId, targetStatus, cookerUserId, cancellationToken);

        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.Status == ResultStatus.Forbidden)
        {
            return Forbid();
        }

        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(Index));
    }
}

[Area("Cooker")]
[Authorize(Policy = AppPolicies.Cooker)]
public sealed class OrderingIngredientsController(
    IIngredientService ingredientService,
    IIngredientOrderService ingredientOrderService,
    TimeProvider timeProvider) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await ingredientService.GetPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> GoToCart(CancellationToken cancellationToken) =>
        View("Cart", await ingredientOrderService.GetCartViewAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> AddToCart(int id, CancellationToken cancellationToken)
    {
        var result = await ingredientOrderService.AddIngredientToCartAsync(id, cancellationToken);
        return result.Status == ResultStatus.NotFound ? NotFound() : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public IActionResult ChangeCart(int ingredientId, decimal newCount)
    {
        var result = ingredientOrderService.UpdateCartItemQuantity(ingredientId, newCount);
        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(GoToCart));
    }

    [HttpPost]
    public IActionResult DeleteFromCart(int id)
    {
        ingredientOrderService.RemoveFromCart(id);
        return RedirectToAction(nameof(GoToCart));
    }

    [HttpPost]
    public IActionResult ClearCart()
    {
        ingredientOrderService.ClearCart();
        return RedirectToAction(nameof(GoToCart));
    }

    [HttpGet]
    public async Task<IActionResult> GoToOrder(CancellationToken cancellationToken)
    {
        var items = await ingredientOrderService.GetCartViewAsync(cancellationToken);
        if (items.Count == 0)
        {
            TempData["ErrorMessage"] = "Кошик інгредієнтів порожній.";
            return RedirectToAction(nameof(Index));
        }

        return View("Order", new IngredientOrderCheckoutViewModel
        {
            OrderDate = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime),
            CartItems = items
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateIngredientOrderDto model, CancellationToken cancellationToken)
    {
        var cookerUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        if (ModelState.IsValid)
        {
            var result = await ingredientOrderService.CreateOrderAsync(model.OrderDate, cookerUserId, cancellationToken);
            if (result.IsSuccess)
            {
                return RedirectToAction(nameof(Index));
            }

            if (result.Status == ResultStatus.Forbidden)
            {
                return Forbid();
            }

            ModelState.AddResultErrors(result);
        }

        var items = await ingredientOrderService.GetCartViewAsync(cancellationToken);
        return View("Order", new IngredientOrderCheckoutViewModel
        {
            OrderDate = model.OrderDate,
            CartItems = items
        });
    }
}
