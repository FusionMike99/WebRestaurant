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
    IRestaurantClock clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await tableReservationService.GetPlacesPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, int page = 1, CancellationToken cancellationToken = default)
    {
        if (id is null)
        {
            return NotFound();
        }

        var place = await tableReservationService.GetPlaceDetailsAsync(
            id.Value,
            page,
            PaginationHelper.DefaultPageSize,
            cancellationToken);
        return place is null ? NotFound() : View(place);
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

        var localNow = clock.LocalNow.DateTime;
        var defaultTime = new DateTime(
            localNow.Year, localNow.Month, localNow.Day, localNow.Hour, localNow.Minute, 0, DateTimeKind.Unspecified)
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
        if (ModelState.IsValid)
        {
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
        }

        var place = await tableReservationService.GetPlaceForEditAsync(model.PlaceId, cancellationToken);
        if (place is not null)
        {
            model.TableNumber = place.Number;
        }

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
            return RedirectToAction(nameof(Details), new { id = placeId });
        }

        return RedirectToAction(nameof(Details), new { id = result.Value });
    }
}
