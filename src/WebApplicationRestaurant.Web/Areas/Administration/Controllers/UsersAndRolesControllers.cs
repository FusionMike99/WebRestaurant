using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.Web.Areas.Administration.Controllers;

[Area("Administration")]
[Authorize(Policy = AppPolicies.AdminIS)]
public sealed class UsersController(IUserManagementService userManagementService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, CancellationToken cancellationToken = default) =>
        View(await userManagementService.GetUsersAsync(page, PaginationHelper.DefaultPageSize, cancellationToken));

    [HttpGet]
    public IActionResult Create() => View(new CreateUserDto());

    [HttpPost]
    public async Task<IActionResult> Create(CreateUserDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await userManagementService.CreateUserAsync(model, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string? id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return NotFound();
        }

        var model = await userManagementService.GetUserForEditAsync(id, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(UserEditDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await userManagementService.UpdateUserAsync(model, cancellationToken);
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

    [HttpPost]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        var actorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var result = await userManagementService.DeleteUserAsync(id, actorUserId, cancellationToken);
        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Deactivate(string id, CancellationToken cancellationToken)
    {
        var actorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var result = await userManagementService.DeactivateUserAsync(id, actorUserId, cancellationToken);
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
    public async Task<IActionResult> Activate(string id, CancellationToken cancellationToken)
    {
        var result = await userManagementService.ActivateUserAsync(id, cancellationToken);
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
    public async Task<IActionResult> Unlock(string id, CancellationToken cancellationToken)
    {
        var result = await userManagementService.UnlockUserAsync(id, cancellationToken);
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

    [HttpGet]
    public async Task<IActionResult> ChangePassword(string? id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return NotFound();
        }

        var user = await userManagementService.GetUserForEditAsync(id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        return View(new AdminResetPasswordDto
        {
            Id = user.Id,
            UserName = user.UserName
        });
    }

    [HttpPost]
    public async Task<IActionResult> ChangePassword(AdminResetPasswordDto model, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid)
        {
            var result = await userManagementService.ResetPasswordAsync(model, cancellationToken);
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

        var user = await userManagementService.GetUserForEditAsync(model.Id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        model.UserName = user.UserName;
        return View(model);
    }
}

[Area("Administration")]
[Authorize(Policy = AppPolicies.AdminIS)]
public sealed class RolesController(IUserManagementService userManagementService) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await userManagementService.GetRolesAsync(cancellationToken));

    [HttpGet]
    public IActionResult Create() => View(new CreateRoleDto());

    [HttpPost]
    public async Task<IActionResult> Create(CreateRoleDto model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await userManagementService.CreateRoleAsync(model.Name, cancellationToken);
        if (result.IsSuccess)
        {
            return RedirectToAction(nameof(Index));
        }

        ModelState.AddResultErrors(result);
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        var result = await userManagementService.DeleteRoleAsync(id, cancellationToken);
        if (!result.IsSuccess && result.Errors.Count > 0)
        {
            TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string? userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return NotFound();
        }

        var model = await userManagementService.GetUserRolesAsync(userId, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(
        string userId,
        List<string>? selectedRoles,
        string? concurrencyStamp,
        CancellationToken cancellationToken)
    {
        var actorUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var result = await userManagementService.UpdateUserRolesAsync(
            userId,
            selectedRoles ?? [],
            actorUserId,
            cancellationToken,
            concurrencyStamp);
        if (result.Status == ResultStatus.NotFound)
        {
            return NotFound();
        }

        if (result.IsSuccess)
        {
            return RedirectToAction("Index", "Users");
        }

        TempData["ErrorMessage"] = string.Join(" ", result.Errors);
        return RedirectToAction(nameof(Edit), new { userId });
    }
}
