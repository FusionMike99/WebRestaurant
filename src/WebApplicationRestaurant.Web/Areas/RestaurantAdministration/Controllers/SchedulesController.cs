using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Scheduling;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.RestaurantAdministration.Controllers;

[Area("RestaurantAdministration")]
[Authorize(Policy = AppPolicies.AdminRes)]
public sealed class SchedulesController(
    IScheduleService scheduleService,
    IUserManagementService userManagementService,
    IRestaurantClock clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await scheduleService.GetPageAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Details(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var schedule = await scheduleService.GetDetailsAsync(id.Value, cancellationToken);
        return schedule is null ? NotFound() : View(schedule);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        await PopulateWaitersAsync(null, cancellationToken);
        return View(new ScheduleEditDto
        {
            WorkingDate = clock.Today
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(ScheduleEditDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await scheduleService.CreateAsync(model, cancellationToken);
            if (result.IsSuccess)
            {
                return RedirectToAction(nameof(EditSchedulePlaces), new { scheduleId = result.Value });
            }

            ModelState.AddResultErrors(result);
        }

        await PopulateWaitersAsync(model.UserId, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
        {
            return NotFound();
        }

        var model = await scheduleService.GetForEditAsync(id.Value, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        await PopulateWaitersAsync(model.UserId, cancellationToken);
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(ScheduleEditDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await scheduleService.UpdateAsync(model, cancellationToken);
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

        await PopulateWaitersAsync(model.UserId, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> EditSchedulePlaces(int scheduleId, CancellationToken cancellationToken)
    {
        var model = await scheduleService.GetSchedulePlacesForEditAsync(scheduleId, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> EditSchedulePlaces(
        int scheduleId,
        List<int>? selectedPlaceIds,
        uint? version,
        CancellationToken cancellationToken)
    {
        var result = await scheduleService.UpdateSchedulePlacesAsync(scheduleId, selectedPlaceIds ?? [], cancellationToken, version);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
            return RedirectToAction(nameof(EditSchedulePlaces), new { scheduleId });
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

        var schedule = await scheduleService.GetDetailsAsync(id.Value, cancellationToken);
        return schedule is null ? NotFound() : View(schedule);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken cancellationToken)
    {
        var result = await scheduleService.DeleteAsync(id, cancellationToken);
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

    private async Task PopulateWaitersAsync(string? selectedUserId, CancellationToken cancellationToken)
    {
        var waiters = await userManagementService.GetWaitersAsync(cancellationToken);
        ViewData["UserId"] = new SelectList(waiters, nameof(WaiterOptionDto.Id), nameof(WaiterOptionDto.FullName), selectedUserId);
    }
}
