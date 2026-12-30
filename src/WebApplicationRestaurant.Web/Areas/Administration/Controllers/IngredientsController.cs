using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.Administration.Controllers;

[Area("Administration")]
[Authorize(Policy = AppPolicies.AdminIS)]
public sealed class IngredientsController(
    IIngredientService ingredientService,
    ILookupService<IngredientUnit> ingredientUnitService,
    IRestaurantClock clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await ingredientService.GetPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var ingredient = await ingredientService.GetDetailsAsync(id.Value, cancellationToken);
        return ingredient is null ? NotFound() : View(ingredient);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        await PopulateUnitsAsync(null, includeArchivedCurrent: false, cancellationToken);
        return View(new IngredientEditDto { DeliveryDate = clock.Today });
    }

    [HttpPost]
    public async Task<IActionResult> Create(IngredientEditDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await ingredientService.CreateAsync(model, cancellationToken);
            if (result.IsSuccess)
            {
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddResultErrors(result);
        }

        await PopulateUnitsAsync(model.IngredientUnitId, includeArchivedCurrent: false, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var model = await ingredientService.GetForEditAsync(id.Value, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        await PopulateUnitsAsync(model.IngredientUnitId, includeArchivedCurrent: true, cancellationToken);
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(IngredientEditDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await ingredientService.UpdateAsync(model, cancellationToken);
            if (result.Status == ResultStatus.NotFound)
            {
                return NotFound();
            }

            if (result.IsSuccess)
            {
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddResultErrors(result);
        }

        var current = await ingredientService.GetForEditAsync(model.Id, cancellationToken);
        await PopulateUnitsAsync(current?.IngredientUnitId, includeArchivedCurrent: true, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var ingredient = await ingredientService.GetDetailsAsync(id.Value, cancellationToken);
        return ingredient is null ? NotFound() : View(ingredient);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        var result = await ingredientService.ArchiveOrDeleteAsync(id, cancellationToken);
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

    private async Task PopulateUnitsAsync(int? selectedUnitId, bool includeArchivedCurrent, CancellationToken cancellationToken)
    {
        var units = includeArchivedCurrent
            ? await ingredientUnitService.GetAllActiveIncludingAsync(selectedUnitId, cancellationToken)
            : await ingredientUnitService.GetAllActiveAsync(cancellationToken);
        ViewData["IngredientUnitId"] = new SelectList(units, nameof(LookupItemDto.Id), nameof(LookupItemDto.Name), selectedUnitId);
    }
}
