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
public sealed class DishesController(
    IDishService dishService,
    ILookupService<Category> categoryService,
    ILookupService<DishUnit> dishUnitService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await dishService.GetPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var dish = await dishService.GetDetailsAsync(id.Value, cancellationToken);
        return dish is null ? NotFound() : View(dish);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        await PopulateLookupsAsync(null, null, includeArchivedCurrent: false, cancellationToken);
        return View(new DishEditDto());
    }

    [HttpPost]
    public async Task<IActionResult> Create(DishEditDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await dishService.CreateAsync(model, cancellationToken);
            if (result.IsSuccess)
            {
                return RedirectToAction(nameof(EditRecipe), new { dishId = result.Value });
            }

            ModelState.AddResultErrors(result);
        }

        await PopulateLookupsAsync(model.CategoryId, model.DishUnitId, includeArchivedCurrent: false, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var model = await dishService.GetForEditAsync(id.Value, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        await PopulateLookupsAsync(model.CategoryId, model.DishUnitId, includeArchivedCurrent: true, cancellationToken);
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(DishEditDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await dishService.UpdateAsync(model, cancellationToken);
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

        var current = await dishService.GetForEditAsync(model.Id, cancellationToken);
        await PopulateLookupsAsync(current?.CategoryId, current?.DishUnitId, includeArchivedCurrent: true, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> EditRecipe(int dishId, CancellationToken cancellationToken)
    {
        var model = await dishService.GetRecipeForEditAsync(dishId, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> EditRecipe(DishRecipeEditDto model, CancellationToken cancellationToken)
    {
        for (var i = 0; i < model.Items.Count; i++)
        {
            if (!model.Items[i].IsSelected)
            {
                ModelState.Remove($"Items[{i}].Quantity");
            }
        }

        if (ModelState.IsValid)
        {
            var result = await dishService.UpdateRecipeAsync(model.DishId, model.Items, cancellationToken, model.Version);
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

        var refreshed = await dishService.GetRecipeForEditAsync(model.DishId, cancellationToken);
        if (refreshed is null)
        {
            return NotFound();
        }

        var metadataById = refreshed.Items.ToDictionary(i => i.IngredientId);
        model.DishName = refreshed.DishName;
        model.Version = refreshed.Version;
        foreach (var item in model.Items)
        {
            if (metadataById.TryGetValue(item.IngredientId, out var meta))
            {
                item.IngredientName = meta.IngredientName;
                item.UnitName = meta.UnitName;
                item.IsArchivedIngredient = meta.IsArchivedIngredient;
            }
        }

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var dish = await dishService.GetDetailsAsync(id.Value, cancellationToken);
        return dish is null ? NotFound() : View(dish);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        var result = await dishService.ArchiveOrDeleteAsync(id, cancellationToken);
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

    private async Task PopulateLookupsAsync(
        int? selectedCategoryId,
        int? selectedUnitId,
        bool includeArchivedCurrent,
        CancellationToken cancellationToken)
    {
        var categories = includeArchivedCurrent
            ? await categoryService.GetAllActiveIncludingAsync(selectedCategoryId, cancellationToken)
            : await categoryService.GetAllActiveAsync(cancellationToken);
        var units = includeArchivedCurrent
            ? await dishUnitService.GetAllActiveIncludingAsync(selectedUnitId, cancellationToken)
            : await dishUnitService.GetAllActiveAsync(cancellationToken);

        ViewData["CategoryId"] = new SelectList(categories, nameof(LookupItemDto.Id), nameof(LookupItemDto.Name), selectedCategoryId);
        ViewData["DishUnitId"] = new SelectList(units, nameof(LookupItemDto.Id), nameof(LookupItemDto.Name), selectedUnitId);
    }
}
