using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Infrastructure.Data;

namespace WebApplicationRestaurant.Infrastructure.Identity;

public sealed class UserManagementService(
    ApplicationContext context,
    UserManager<User> userManager,
    RoleManager<IdentityRole> roleManager,
    TimeProvider timeProvider,
    ILogger<UserManagementService> logger) : IUserManagementService
{
    public async Task<PagedResult<UserListItemDto>> GetUsersAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var now = timeProvider.GetUtcNow();
        var query = userManager.Users
            .AsNoTracking()
            .OrderBy(u => u.Surname)
            .ThenBy(u => u.Name)
            .ThenBy(u => u.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var users = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.Email,
                u.Name,
                u.Surname,
                u.LockoutEnd
            })
            .ToListAsync(cancellationToken);

        var userIds = users.Select(u => u.Id).ToList();
        var rolesByUser = userIds.Count == 0
            ? []
            : await (
                from ur in context.UserRoles.AsNoTracking()
                join r in context.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where userIds.Contains(ur.UserId) && r.Name != null
                select new { ur.UserId, RoleName = r.Name! })
                .ToListAsync(cancellationToken);

        var roleLookup = rolesByUser
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.RoleName).OrderBy(n => n).ToList());

        var items = users.Select(u => new UserListItemDto(
            u.Id,
            u.UserName ?? string.Empty,
            u.Email ?? string.Empty,
            u.Name,
            u.Surname,
            roleLookup.GetValueOrDefault(u.Id, []),
            u.LockoutEnd.HasValue && u.LockoutEnd.Value > now)).ToList();

        return new PagedResult<UserListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<UserEditDto?> GetUserForEditAsync(string id, CancellationToken cancellationToken = default)
    {
        var user = await userManager.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

        return user is null
            ? null
            : new UserEditDto
            {
                Id = user.Id,
                UserName = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                Name = user.Name,
                Surname = user.Surname
            };
    }

    public async Task<IReadOnlyList<WaiterOptionDto>> GetWaitersAsync(CancellationToken cancellationToken = default)
    {
        var waiters = await userManager.GetUsersInRoleAsync(AppRoles.Waiter);
        return waiters
            .OrderBy(w => w.Surname)
            .ThenBy(w => w.Name)
            .Select(w => new WaiterOptionDto(w.Id, $"{w.Name} {w.Surname}"))
            .ToList();
    }

    public async Task<bool> IsWaiterAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var normalizedWaiter = AppRoles.Waiter.ToUpperInvariant();
        return await (
            from ur in context.UserRoles.AsNoTracking()
            join r in context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == userId && r.NormalizedName == normalizedWaiter
            select ur.UserId).AnyAsync(cancellationToken);
    }

    public async Task<Result<string>> CreateUserAsync(CreateUserDto dto, CancellationToken cancellationToken = default)
    {
        var user = new User
        {
            UserName = dto.UserName.Trim(),
            Email = dto.Email.Trim(),
            Name = dto.Name.Trim(),
            Surname = dto.Surname.Trim()
        };

        var result = await userManager.CreateAsync(user, dto.Password);
        if (result.Succeeded)
        {
            logger.UserCreated(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_created"));
            return Result<string>.Ok(user.Id);
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserCreateFailed(string.Join("; ", errors));
        return Result<string>.ValidationError(errors);
    }

    public async Task<Result> UpdateUserAsync(UserEditDto dto, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(dto.Id);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        user.UserName = dto.UserName.Trim();
        user.Email = dto.Email.Trim();
        user.Name = dto.Name.Trim();
        user.Surname = dto.Surname.Trim();

        var result = await userManager.UpdateAsync(user);
        if (result.Succeeded)
        {
            logger.UserUpdated(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_updated"));
            return Result.Ok();
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserUpdateFailed(user.Id, string.Join("; ", errors));
        return Result.ValidationError(errors);
    }

    public async Task<Result> DeleteUserAsync(
        string id,
        string? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(actorUserId) && string.Equals(id, actorUserId, StringComparison.Ordinal))
        {
            return Result.ValidationError("Неможливо видалити власний обліковий запис.");
        }

        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        if (await IsLastAdminISAsync(id, cancellationToken))
        {
            return Result.ValidationError("У системі має залишатися щонайменше один адміністратор ІС.");
        }

        var hasBusinessRecords = await context.Orders.AsNoTracking().AnyAsync(o => o.UserId == id, cancellationToken)
            || await context.OrderIngredients.AsNoTracking().AnyAsync(o => o.UserId == id, cancellationToken)
            || await context.Schedules.AsNoTracking().AnyAsync(s => s.UserId == id, cancellationToken);

        if (hasBusinessRecords)
        {
            return Result.ValidationError(
                "Неможливо видалити користувача, оскільки існують пов'язані замовлення або графіки робіт.");
        }

        var result = await userManager.DeleteAsync(user);
        if (result.Succeeded)
        {
            logger.UserDeleted(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_deleted"));
            return Result.Ok();
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserDeleteFailed(user.Id, string.Join("; ", errors));
        return Result.ValidationError(errors);
    }

    public async Task<Result> ResetPasswordAsync(AdminResetPasswordDto dto, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(dto.Id);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
        var result = await userManager.ResetPasswordAsync(user, resetToken, dto.NewPassword);
        if (result.Succeeded)
        {
            await userManager.UpdateSecurityStampAsync(user);
            logger.UserPasswordChanged(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "password_reset"));
            return Result.Ok();
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserPasswordChangeFailed(user.Id, string.Join("; ", errors));
        return Result.ValidationError(errors);
    }

    public async Task<Result> UnlockUserAsync(string id, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        var lockoutResult = await userManager.SetLockoutEndDateAsync(user, null);
        if (!lockoutResult.Succeeded)
        {
            return Result.ValidationError(lockoutResult.Errors.Select(e => e.Description));
        }

        var resetResult = await userManager.ResetAccessFailedCountAsync(user);
        if (!resetResult.Succeeded)
        {
            return Result.ValidationError(resetResult.Errors.Select(e => e.Description));
        }

        logger.UserUnlocked(user.Id);
        RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_unlocked"));
        return Result.Ok();
    }

    public async Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default) =>
        await roleManager.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new RoleListItemDto(r.Id, r.Name ?? string.Empty))
            .ToListAsync(cancellationToken);

    public async Task<Result> CreateRoleAsync(string roleName, CancellationToken cancellationToken = default)
    {
        var trimmed = roleName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return Result.ValidationError("Назва ролі є обов'язковою.");
        }

        var result = await roleManager.CreateAsync(new IdentityRole(trimmed));
        if (result.Succeeded)
        {
            logger.RoleCreated(trimmed);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "role_created"));
            return Result.Ok();
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.RoleCreateFailed(trimmed, string.Join("; ", errors));
        return Result.ValidationError(errors);
    }

    public async Task<Result> DeleteRoleAsync(string roleId, CancellationToken cancellationToken = default)
    {
        var role = await roleManager.FindByIdAsync(roleId);
        if (role is null)
        {
            return Result.NotFound("Роль не знайдено.");
        }

        if (role.Name is not null && AppRoles.All.Contains(role.Name, StringComparer.OrdinalIgnoreCase))
        {
            return Result.ValidationError("Системну роль неможливо видалити.");
        }

        var result = await roleManager.DeleteAsync(role);
        if (result.Succeeded)
        {
            logger.RoleDeleted(role.Id, role.Name ?? string.Empty);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "role_deleted"));
            return Result.Ok();
        }

        return Result.ValidationError(result.Errors.Select(e => e.Description));
    }

    public async Task<UserRolesEditDto?> GetUserRolesAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return null;
        }

        var userRoles = await userManager.GetRolesAsync(user);
        var allRoles = await roleManager.Roles
            .AsNoTracking()
            .Where(r => r.Name != null)
            .OrderBy(r => r.Name)
            .Select(r => r.Name!)
            .ToListAsync(cancellationToken);

        return new UserRolesEditDto
        {
            UserId = user.Id,
            UserName = user.UserName ?? string.Empty,
            UserEmail = user.Email ?? string.Empty,
            AllRoles = allRoles,
            SelectedRoles = userRoles.ToList()
        };
    }

    public async Task<Result> UpdateUserRolesAsync(
        string userId,
        IReadOnlyCollection<string> roles,
        string? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        return await context.ExecuteInTransactionAsync(async ct =>
        {
            var currentRoles = await userManager.GetRolesAsync(user);
            var desiredRoles = roles.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal).ToList();

            var addedRoles = desiredRoles.Except(currentRoles, StringComparer.Ordinal).ToList();
            var removedRoles = currentRoles.Except(desiredRoles, StringComparer.Ordinal).ToList();

            if (removedRoles.Contains(AppRoles.AdminIS, StringComparer.OrdinalIgnoreCase)
                && await IsLastAdminISAsync(userId, ct))
            {
                return Result.ValidationError("У системі має залишатися щонайменше один адміністратор ІС.");
            }

            if (addedRoles.Count > 0)
            {
                var addResult = await userManager.AddToRolesAsync(user, addedRoles);
                if (!addResult.Succeeded)
                {
                    return Result.ValidationError(addResult.Errors.Select(e => e.Description));
                }
            }

            if (removedRoles.Count > 0)
            {
                var removeResult = await userManager.RemoveFromRolesAsync(user, removedRoles);
                if (!removeResult.Succeeded)
                {
                    return Result.ValidationError(removeResult.Errors.Select(e => e.Description));
                }
            }

            if (addedRoles.Count > 0 || removedRoles.Count > 0)
            {
                await userManager.UpdateSecurityStampAsync(user);
            }

            logger.UserRolesUpdated(user.Id, string.Join(", ", addedRoles), string.Join(", ", removedRoles));
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "roles_updated"));
            return Result.Ok();
        }, cancellationToken);
    }

    private async Task<bool> IsLastAdminISAsync(string userId, CancellationToken cancellationToken)
    {
        var normalizedAdminRole = AppRoles.AdminIS.ToUpperInvariant();
        var adminUserIds = await (
            from ur in context.UserRoles.AsNoTracking()
            join r in context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where r.NormalizedName == normalizedAdminRole
            select ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return adminUserIds.Count == 1 && string.Equals(adminUserIds[0], userId, StringComparison.Ordinal);
    }
}
