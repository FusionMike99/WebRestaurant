using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.Waiter.Controllers;

[Area("Waiter")]
[Authorize(Policy = AppPolicies.Waiter)]
public sealed class BookingTablesController(
    ITableReservationService tableReservationService,
    TimeProvider timeProvider) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await tableReservationService.GetPlacesPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var place = await tableReservationService.GetPlaceDetailsAsync(id.Value, cancellationToken);
        return place is null ? NotFound() : View(place);
    }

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
    public async Task<IActionResult> BookTable(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var place = await tableReservationService.GetPlaceForEditAsync(id.Value, cancellationToken);
        if (place is null)
        {
            return NotFound();
        }

        var localNow = timeProvider.GetLocalNow();
        var defaultTime = new DateTimeOffset(
            localNow.Year, localNow.Month, localNow.Day, localNow.Hour, localNow.Minute, 0, localNow.Offset)
            .AddHours(1);

        return View(new CreateReservationDto
        {
            PlaceId = place.Id,
            TableNumber = place.Number,
            ReserveTime = defaultTime
        });
    }

    [HttpPost]
    public async Task<IActionResult> BookTable(CreateReservationDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await tableReservationService.BookTableAsync(model, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Details), new { id = model.PlaceId });
        }

        ModelState.AddResultErrors(result);
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> CancelReservation(int reservationId, int placeId, CancellationToken cancellationToken)
    {
        var result = await tableReservationService.CancelReservationAsync(reservationId, cancellationToken);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(Details), new { id = placeId });
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var place = await tableReservationService.GetPlaceDetailsAsync(id.Value, cancellationToken);
        return place is null ? NotFound() : View(place);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        await tableReservationService.ArchiveOrDeletePlaceAsync(id, cancellationToken);
        return RedirectToAction(nameof(Index));
    }
}
