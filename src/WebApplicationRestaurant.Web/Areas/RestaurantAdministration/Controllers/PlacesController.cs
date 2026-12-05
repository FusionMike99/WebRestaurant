using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.RestaurantAdministration.Controllers;

[Area("RestaurantAdministration")]
[Authorize(Policy = AppPolicies.AdminRes)]
public sealed class PlacesController(ITableReservationService tableReservationService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await tableReservationService.GetPlacesPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public IActionResult Create() => View(new PlaceEditDto());

    [HttpPost]
    public async Task<IActionResult> Create(PlaceEditDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await tableReservationService.CreatePlaceAsync(model, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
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

        var model = await tableReservationService.GetPlaceForEditAsync(id.Value, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(PlaceEditDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await tableReservationService.UpdatePlaceAsync(model, cancellationToken);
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
    public async Task<IActionResult> Delete(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var place = await tableReservationService.GetPlaceDetailsAsync(id.Value, 1, PaginationHelper.DefaultPageSize, cancellationToken);
        return place is null ? NotFound() : View(place);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        var result = await tableReservationService.ArchiveOrDeletePlaceAsync(id, cancellationToken);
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
