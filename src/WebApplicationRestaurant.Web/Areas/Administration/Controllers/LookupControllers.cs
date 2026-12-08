using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.Administration.Controllers;

[Area("Administration")]
[Authorize(Policy = AppPolicies.AdminIS)]
public abstract class LookupControllerBase<TEntity>(ILookupService<TEntity> lookupService) : Controller
    where TEntity : class, ILookupEntity, new()
{
    protected abstract string EntityTitle { get; }

    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default)
    {
        ViewData["EntityTitle"] = EntityTitle;
        var model = await lookupService.GetPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken);
        return View("LookupIndex", model);
    }

    [HttpGet]
    public IActionResult Create()
    {
        ViewData["EntityTitle"] = EntityTitle;
        return View("LookupCreate", new LookupEditDto());
    }

    [HttpPost]
    public async Task<IActionResult> Create(LookupEditDto model, CancellationToken cancellationToken)
    {
        ViewData["EntityTitle"] = EntityTitle;
        if (!ModelState.IsValid)
        {
            return View("LookupCreate", model);
        }

        var result = await lookupService.CreateAsync(model, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        return View("LookupCreate", model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var model = await lookupService.GetByIdAsync(id.Value, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["EntityTitle"] = EntityTitle;
        return View("LookupEdit", model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(LookupEditDto model, CancellationToken cancellationToken)
    {
        ViewData["EntityTitle"] = EntityTitle;
        if (!ModelState.IsValid)
        {
            return View("LookupEdit", model);
        }

        var result = await lookupService.UpdateAsync(model, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        return View("LookupEdit", model);
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var model = await lookupService.GetByIdAsync(id.Value, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        ViewData["EntityTitle"] = EntityTitle;
        return View("LookupDelete", model);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        var result = await lookupService.ArchiveOrDeleteAsync(id, cancellationToken);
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

public sealed class CategoriesController(ILookupService<Category> service) : LookupControllerBase<Category>(service)
{
    protected override string EntityTitle => "Категорія меню";
}

public sealed class DishUnitsController(ILookupService<DishUnit> service) : LookupControllerBase<DishUnit>(service)
{
    protected override string EntityTitle => "Одиниця виміру страви";
}

public sealed class IngredientUnitsController(ILookupService<IngredientUnit> service) : LookupControllerBase<IngredientUnit>(service)
{
    protected override string EntityTitle => "Одиниця виміру інгредієнта";
}
