using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.MenuPlanning;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.RestaurantAdministration.Controllers;

[Area("RestaurantAdministration")]
[Authorize(Policy = AppPolicies.AdminRes)]
public sealed class MenuPlansController(
    IMenuPlanService menuPlanService,
    IRestaurantClock clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await menuPlanService.GetPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var plan = await menuPlanService.GetDetailsAsync(id.Value, cancellationToken);
        return plan is null ? NotFound() : View(plan);
    }

    [HttpGet]
    public IActionResult Create()
    {
        var today = clock.Today;
        return View(new MenuPlanEditDto
        {
            PlanStartDate = today,
            PlanEndDate = today.AddDays(6)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(MenuPlanEditDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await menuPlanService.CreateAsync(model, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(EditMenuDishes), new { menuId = result.Value });
        }

        ModelState.AddResultErrors(result);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var model = await menuPlanService.GetForEditAsync(id.Value, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(MenuPlanEditDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await menuPlanService.UpdateAsync(model, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> EditMenuDishes(int menuId, CancellationToken cancellationToken)
    {
        var model = await menuPlanService.GetMenuDishesForEditAsync(menuId, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> EditMenuDishes(
        int menuId,
        List<int>? selectedDishIds,
        uint? version,
        CancellationToken cancellationToken)
    {
        var result = await menuPlanService.UpdateMenuDishesAsync(menuId, selectedDishIds ?? [], cancellationToken, version);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
            return RedirectToAction(nameof(EditMenuDishes), new { menuId });
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var plan = await menuPlanService.GetDetailsAsync(id.Value, cancellationToken);
        return plan is null ? NotFound() : View(plan);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        var result = await menuPlanService.DeleteAsync(id, cancellationToken);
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
}
