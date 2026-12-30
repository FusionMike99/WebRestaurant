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
    IRestaurantClock clock,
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
                u.LockoutEnd,
                u.IsActive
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
            u.LockoutEnd.HasValue && u.LockoutEnd.Value > now,
            u.IsActive)).ToList();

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
                ConcurrencyStamp = user.ConcurrencyStamp,
                UserName = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                Name = user.Name,
                Surname = user.Surname
            };
    }

    public async Task<IReadOnlyList<WaiterOptionDto>> GetWaitersAsync(CancellationToken cancellationToken = default)
    {
        var normalizedWaiter = AppRoles.Waiter.ToUpperInvariant();
        return await (
            from u in context.Users.AsNoTracking()
            join ur in context.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where u.IsActive && r.NormalizedName == normalizedWaiter
            orderby u.Surname, u.Name, u.Id
            select new WaiterOptionDto(u.Id, u.Name + " " + u.Surname))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> IsWaiterAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var normalizedWaiter = AppRoles.Waiter.ToUpperInvariant();
        return await (
            from u in context.Users.AsNoTracking()
            join ur in context.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where u.Id == userId && u.IsActive && r.NormalizedName == normalizedWaiter
            select u.Id).AnyAsync(cancellationToken);
    }

    public async Task<Result<string>> CreateUserAsync(CreateUserDto dto, CancellationToken cancellationToken = default)
    {
        var user = new User
        {
            UserName = dto.UserName.Trim(),
            Email = dto.Email.Trim(),
            Name = dto.Name.Trim(),
            Surname = dto.Surname.Trim(),
            IsActive = true
        };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, dto.Password);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            logger.UserCreateFailed("UniqueConstraintViolation");
            return Result<string>.ValidationError("Користувач з таким логіном або email вже існує.");
        }

        if (result.Succeeded)
        {
            logger.UserCreated(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_created"));
            return Result<string>.Ok(user.Id);
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserCreateFailed(string.Join("; ", result.Errors.Select(e => e.Code)));
        return Result<string>.ValidationError(errors);
    }

    public async Task<Result> UpdateUserAsync(UserEditDto dto, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(dto.Id);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        if (!string.IsNullOrWhiteSpace(dto.ConcurrencyStamp))
        {
            if (!string.Equals(user.ConcurrencyStamp, dto.ConcurrencyStamp, StringComparison.Ordinal))
            {
                logger.UserUpdateFailed(user.Id, "ConcurrencyFailure");
                return Result.Conflict("Дані користувача були змінені іншим адміністратором. Оновіть сторінку та спробуйте ще раз.");
            }

            context.Entry(user).Property(u => u.ConcurrencyStamp).OriginalValue = dto.ConcurrencyStamp;
        }

        var trimmedUserName = dto.UserName.Trim();
        var trimmedEmail = dto.Email.Trim();
        var identityChanged = !string.Equals(user.UserName, trimmedUserName, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(user.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase);

        user.UserName = trimmedUserName;
        user.Email = trimmedEmail;
        user.Name = dto.Name.Trim();
        user.Surname = dto.Surname.Trim();

        IdentityResult result;
        try
        {
            result = await userManager.UpdateAsync(user);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            logger.UserUpdateFailed(user.Id, "ConcurrencyFailure");
            return Result.Conflict("Дані користувача були змінені іншим адміністратором. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            logger.UserUpdateFailed(user.Id, "UniqueConstraintViolation");
            return Result.ValidationError("Користувач з таким логіном або email вже існує.");
        }

        if (result.Succeeded)
        {
            if (identityChanged)
            {
                await userManager.UpdateSecurityStampAsync(user);
            }

            logger.UserUpdated(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_updated"));
            return Result.Ok();
        }

        if (result.Errors.Any(e => string.Equals(e.Code, "ConcurrencyFailure", StringComparison.Ordinal)))
        {
            logger.UserUpdateFailed(user.Id, "ConcurrencyFailure");
            return Result.Conflict("Дані користувача були змінені іншим адміністратором. Оновіть сторінку та спробуйте ще раз.");
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserUpdateFailed(user.Id, string.Join("; ", result.Errors.Select(e => e.Code)));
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

        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockRoleRowAsync(AppRoles.AdminIS.ToUpperInvariant(), ct);

            var user = await userManager.FindByIdAsync(id);
            if (user is null)
            {
                return Result.NotFound("Користувача не знайдено.");
            }

            if (await IsLastAdminISAsync(id, ct))
            {
                return Result.ValidationError("У системі має залишатися щонайменше один адміністратор ІС.");
            }

            var hasBusinessRecords = await context.Orders.AsNoTracking().AnyAsync(o => o.UserId == id, ct)
                || await context.OrderIngredients.AsNoTracking().AnyAsync(o => o.UserId == id, ct)
                || await context.Schedules.AsNoTracking().AnyAsync(s => s.UserId == id, ct)
                || await context.OrderItems.AsNoTracking().AnyAsync(oi => oi.CookerUserId == id, ct);

            if (hasBusinessRecords)
            {
                return Result.ValidationError(
                    "Неможливо видалити користувача, оскільки існують пов'язані замовлення, позиції кухні або графіки робіт.");
            }

            IdentityResult result;
            try
            {
                result = await userManager.DeleteAsync(user);
            }
            catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
            {
                context.ClearChangeTracker();
                logger.UserDeleteFailed(user.Id, "ForeignKeyViolation");
                return Result.ValidationError(
                    "Неможливо видалити користувача, оскільки існують пов'язані замовлення, позиції кухні або графіки робіт.");
            }

            if (result.Succeeded)
            {
                logger.UserDeleted(user.Id);
                RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_deleted"));
                return Result.Ok();
            }

            var errors = result.Errors.Select(e => e.Description).ToList();
            logger.UserDeleteFailed(user.Id, string.Join("; ", result.Errors.Select(e => e.Code)));
            return Result.ValidationError(errors);
        }, cancellationToken);
    }

    public async Task<Result> DeactivateUserAsync(
        string id,
        string? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(actorUserId) && string.Equals(id, actorUserId, StringComparison.Ordinal))
        {
            return Result.ValidationError("Неможливо деактивувати власний обліковий запис.");
        }

        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockRoleRowAsync(AppRoles.AdminIS.ToUpperInvariant(), ct);

            var user = await userManager.FindByIdAsync(id);
            if (user is null)
            {
                return Result.NotFound("Користувача не знайдено.");
            }

            if (!user.IsActive)
            {
                return Result.ValidationError("Користувача вже деактивовано.");
            }

            if (await IsLastAdminISAsync(id, ct))
            {
                return Result.ValidationError("У системі має залишатися щонайменше один активний адміністратор ІС.");
            }

            var today = clock.Today;
            var futureSchedules = await context.Schedules
                .Where(s => s.UserId == id && s.WorkingDate >= today)
                .ToListAsync(ct);
            if (futureSchedules.Count > 0)
            {
                context.Schedules.RemoveRange(futureSchedules);
            }

            user.IsActive = false;
            user.LockoutEnd = DateTimeOffset.MaxValue;

            var updateResult = await userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                return Result.ValidationError(updateResult.Errors.Select(e => e.Description));
            }

            var stampResult = await userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                return Result.ValidationError(stampResult.Errors.Select(e => e.Description));
            }

            logger.UserDeactivated(user.Id, actorUserId ?? "unknown");
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_deactivated"));
            return Result.Ok();
        }, cancellationToken);
    }

    public async Task<Result> ActivateUserAsync(string id, CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null)
        {
            return Result.NotFound("Користувача не знайдено.");
        }

        user.IsActive = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;

        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            return Result.ValidationError(updateResult.Errors.Select(e => e.Description));
        }

        var stampResult = await userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            return Result.ValidationError(stampResult.Errors.Select(e => e.Description));
        }

        logger.UserActivated(user.Id);
        RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "user_activated"));
        return Result.Ok();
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
            logger.UserPasswordChanged(user.Id);
            RestaurantTelemetry.AdminUserEvents.Add(1, new KeyValuePair<string, object?>("action", "password_reset"));
            return Result.Ok();
        }

        var errors = result.Errors.Select(e => e.Description).ToList();
        logger.UserPasswordChangeFailed(user.Id, string.Join("; ", result.Errors.Select(e => e.Code)));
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
        logger.RoleCreateFailed(trimmed, string.Join("; ", result.Errors.Select(e => e.Code)));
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
            ConcurrencyStamp = user.ConcurrencyStamp,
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
        CancellationToken cancellationToken = default,
        string? concurrencyStamp = null)
    {
        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockRoleRowAsync(AppRoles.AdminIS.ToUpperInvariant(), ct);

            var user = await userManager.FindByIdAsync(userId);
            if (user is null)
            {
                return Result.NotFound("Користувача не знайдено.");
            }

            if (!string.IsNullOrWhiteSpace(concurrencyStamp))
            {
                if (!string.Equals(user.ConcurrencyStamp, concurrencyStamp, StringComparison.Ordinal))
                {
                    logger.UserUpdateFailed(user.Id, "ConcurrencyFailure");
                    return Result.Conflict("Ролі користувача були змінені іншим адміністратором. Оновіть сторінку та спробуйте ще раз.");
                }

                context.Entry(user).Property(u => u.ConcurrencyStamp).OriginalValue = concurrencyStamp;
            }

            var requestedRoles = roles
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var validRolesByName = (await roleManager.Roles
                .AsNoTracking()
                .Where(r => r.Name != null)
                .Select(r => r.Name!)
                .ToListAsync(ct))
                .ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);

            var unknownRoles = requestedRoles
                .Where(r => !validRolesByName.ContainsKey(r))
                .ToList();
            if (unknownRoles.Count > 0)
            {
                return Result.ValidationError($"Невідомі ролі: {string.Join(", ", unknownRoles)}.");
            }

            var desiredRoles = requestedRoles
                .Select(r => validRolesByName[r])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var currentRoles = await userManager.GetRolesAsync(user);

            var addedRoles = desiredRoles.Except(currentRoles, StringComparer.OrdinalIgnoreCase).ToList();
            var removedRoles = currentRoles.Except(desiredRoles, StringComparer.OrdinalIgnoreCase).ToList();

            if (removedRoles.Contains(AppRoles.AdminIS, StringComparer.OrdinalIgnoreCase)
                && await IsLastAdminISAsync(userId, ct))
            {
                return Result.ValidationError("У системі має залишатися щонайменше один активний адміністратор ІС.");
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

                if (removedRoles.Contains(AppRoles.Waiter, StringComparer.OrdinalIgnoreCase))
                {
                    var today = clock.Today;
                    var futureSchedules = await context.Schedules
                        .Where(s => s.UserId == userId && s.WorkingDate > today)
                        .ToListAsync(ct);
                    if (futureSchedules.Count > 0)
                    {
                        context.Schedules.RemoveRange(futureSchedules);
                        await context.SaveChangesAsync(ct);
                    }
                }
            }

            if (addedRoles.Count > 0 || removedRoles.Count > 0)
            {
                var stampResult = await userManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    var isConcurrency = stampResult.Errors.Any(e =>
                        string.Equals(e.Code, "ConcurrencyFailure", StringComparison.Ordinal));
                    var errors = stampResult.Errors.Select(e => e.Description);
                    return isConcurrency
                        ? Result.Conflict("Дані користувача були змінені іншим адміністратором. Оновіть сторінку та спробуйте ще раз.")
                        : Result.ValidationError(errors);
                }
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
            from u in context.Users.AsNoTracking()
            join ur in context.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in context.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where u.IsActive && r.NormalizedName == normalizedAdminRole
            select u.Id)
            .Distinct()
            .ToListAsync(cancellationToken);

        return adminUserIds.Count == 1 && string.Equals(adminUserIds[0], userId, StringComparison.Ordinal);
    }
}
