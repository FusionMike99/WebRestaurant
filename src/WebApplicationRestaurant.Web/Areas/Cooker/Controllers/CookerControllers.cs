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
public sealed class ChangingDishStatusesController(
    IKitchenService kitchenService,
    IDishService dishService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await kitchenService.GetPendingDishesAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Recipe(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var dish = await dishService.GetDetailsAsync(id.Value, includeArchived: true, cancellationToken);
        return dish is null ? NotFound() : View(dish);
    }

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
            if (result.Errors.Count > 0)
            {
                TempData["ErrorMessage"] = string.Join(" ", result.Errors);
                return RedirectToAction(nameof(Index));
            }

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
    IRestaurantClock clock) : Controller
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
    public async Task<IActionResult> ChangeCart(int ingredientId, decimal newCount, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Некоректна кількість інгредієнта.";
            return RedirectToAction(nameof(GoToCart));
        }

        var result = await ingredientOrderService.UpdateCartItemQuantityAsync(ingredientId, newCount, cancellationToken);
        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(GoToCart));
    }

    [HttpPost]
    public async Task<IActionResult> DeleteFromCart(int id, CancellationToken cancellationToken)
    {
        await ingredientOrderService.RemoveFromCartAsync(id, cancellationToken);
        return RedirectToAction(nameof(GoToCart));
    }

    [HttpPost]
    public async Task<IActionResult> ClearCart(CancellationToken cancellationToken)
    {
        await ingredientOrderService.ClearCartAsync(cancellationToken);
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
            IdempotencyKey = Guid.NewGuid(),
            OrderDate = clock.Today,
            CartItems = items
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateIngredientOrderDto model, CancellationToken cancellationToken)
    {
        var cookerUserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        if (ModelState.IsValid)
        {
            var result = await ingredientOrderService.CreateOrderAsync(
                model.OrderDate,
                cookerUserId,
                model.IdempotencyKey,
                cancellationToken);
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
            IdempotencyKey = model.IdempotencyKey,
            OrderDate = model.OrderDate,
            CartItems = items
        });
    }
}
