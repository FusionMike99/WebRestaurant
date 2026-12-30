using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Domain.Constants;

namespace WebApplicationRestaurant.Web.Areas.Administration.Controllers;

[Area("Administration")]
[Authorize(Policy = AppPolicies.AdminIS)]
public sealed class ChangingOrderIngredientsStatusesController(
    IIngredientOrderService ingredientOrderService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await ingredientOrderService.GetOrdersPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var order = await ingredientOrderService.GetOrderDetailsAsync(id.Value, cancellationToken);
        return order is null ? NotFound() : View(order);
    }

    [HttpPost]
    public async Task<IActionResult> CloseOrder(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var result = await ingredientOrderService.CloseOrderAndReplenishStockAsync(id.Value, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (!result.IsSuccess)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
            return RedirectToAction(nameof(Details), new { id = id.Value });
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> CancelOrder(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var result = await ingredientOrderService.CancelOrderAsync(id.Value, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (!result.IsSuccess)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
            return RedirectToAction(nameof(Details), new { id = id.Value });
        }

        return RedirectToAction(nameof(Index));
    }
}
