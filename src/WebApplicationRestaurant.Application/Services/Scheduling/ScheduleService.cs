using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Services.Scheduling;

public interface IScheduleService
{
    Task<PagedResult<ScheduleListItemDto>> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<ScheduleDetailsDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);
    Task<ScheduleEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(ScheduleEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(ScheduleEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default);
    Task<SchedulePlacesEditDto?> GetSchedulePlacesForEditAsync(int scheduleId, CancellationToken cancellationToken = default);
    Task<Result> UpdateSchedulePlacesAsync(int scheduleId, IReadOnlyCollection<int> placeIds, CancellationToken cancellationToken = default, uint? version = null);
    Task<IReadOnlyList<PlaceOptionDto>> GetWaiterPlacesForDateAsync(string waiterUserId, DateOnly date, CancellationToken cancellationToken = default);
}

public sealed class ScheduleService(
    IApplicationDbContext context,
    IUserManagementService userManagementService,
    ILogger<ScheduleService> logger) : IScheduleService
{
    public async Task<PagedResult<ScheduleListItemDto>> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.Schedules
            .AsNoTracking()
            .OrderByDescending(s => s.WorkingDate)
            .ThenBy(s => s.User.Surname)
            .ThenBy(s => s.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(s => new ScheduleListItemDto(
                s.Id,
                s.WorkingDate,
                s.UserId,
                s.User.Name + " " + s.User.Surname,
                s.Places.Count(p => !p.IsArchived)))
            .ToListAsync(cancellationToken);

        return new PagedResult<ScheduleListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<ScheduleDetailsDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Schedules
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new ScheduleDetailsDto(
                s.Id,
                s.WorkingDate,
                s.UserId,
                s.User.Name + " " + s.User.Surname,
                s.Places
                    .Where(p => !p.IsArchived)
                    .OrderBy(p => p.Number)
                    .Select(p => new PlaceOptionDto(p.Id, p.Number))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<ScheduleEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Schedules
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new ScheduleEditDto
            {
                Id = s.Id,
                Version = s.Version,
                WorkingDate = s.WorkingDate,
                UserId = s.UserId
            })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreateAsync(ScheduleEditDto dto, CancellationToken cancellationToken = default)
    {
        if (!dto.WorkingDate.HasValue)
        {
            return Result<int>.ValidationError("Дата роботи є обов'язковою.");
        }

        if (!await userManagementService.IsWaiterAsync(dto.UserId, cancellationToken))
        {
            return Result<int>.ValidationError("Обраний співробітник не є офіціантом або не існує.");
        }

        var workingDate = dto.WorkingDate.Value;
        var duplicateExists = await context.Schedules
            .AsNoTracking()
            .AnyAsync(s => s.WorkingDate == workingDate && s.UserId == dto.UserId, cancellationToken);
        if (duplicateExists)
        {
            return Result<int>.ValidationError(
                $"Для даного співробітника вже існує графік на {workingDate:dd.MM.yyyy}.");
        }

        var schedule = new Schedule
        {
            WorkingDate = workingDate,
            UserId = dto.UserId
        };

        context.Schedules.Add(schedule);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError(
                $"Для даного співробітника вже існує графік на {workingDate:dd.MM.yyyy}.");
        }

        logger.CatalogOperationCompleted(nameof(Schedule), schedule.Id, "created");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Schedule)),
            new KeyValuePair<string, object?>("action", "created"));

        return Result<int>.Ok(schedule.Id);
    }

    public async Task<Result> UpdateAsync(ScheduleEditDto dto, CancellationToken cancellationToken = default)
    {
        if (!dto.WorkingDate.HasValue)
        {
            return Result.ValidationError("Дата роботи є обов'язковою.");
        }

        var schedule = await context.Schedules.FirstOrDefaultAsync(s => s.Id == dto.Id, cancellationToken);
        if (schedule is null)
        {
            return Result.NotFound();
        }

        if (!await userManagementService.IsWaiterAsync(dto.UserId, cancellationToken))
        {
            return Result.ValidationError("Обраний співробітник не є офіціантом або не існує.");
        }

        var workingDate = dto.WorkingDate.Value;
        var duplicateExists = await context.Schedules
            .AsNoTracking()
            .AnyAsync(s => s.Id != dto.Id && s.WorkingDate == workingDate && s.UserId == dto.UserId, cancellationToken);
        if (duplicateExists)
        {
            return Result.ValidationError(
                $"Для даного співробітника вже існує графік на {workingDate:dd.MM.yyyy}.");
        }

        context.SetOriginalVersion(schedule, dto.Version);
        schedule.WorkingDate = workingDate;
        schedule.UserId = dto.UserId;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Графік був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.ValidationError(
                $"Для даного співробітника вже існує графік на {workingDate:dd.MM.yyyy}.");
        }

        logger.CatalogOperationCompleted(nameof(Schedule), schedule.Id, "updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Schedule)),
            new KeyValuePair<string, object?>("action", "updated"));

        return Result.Ok();
    }

    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var schedule = await context.Schedules.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (schedule is null)
        {
            return Result.NotFound();
        }

        context.Schedules.Remove(schedule);
        await context.SaveChangesAsync(cancellationToken);

        logger.CatalogOperationCompleted(nameof(Schedule), id, "deleted");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Schedule)),
            new KeyValuePair<string, object?>("action", "deleted"));

        return Result.Ok();
    }

    public async Task<SchedulePlacesEditDto?> GetSchedulePlacesForEditAsync(int scheduleId, CancellationToken cancellationToken = default)
    {
        var schedule = await context.Schedules
            .AsNoTracking()
            .Where(s => s.Id == scheduleId)
            .Select(s => new
            {
                s.Id,
                s.Version,
                s.WorkingDate,
                WaiterFullName = s.User.Name + " " + s.User.Surname,
                PlaceIds = s.Places.Select(p => p.Id).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (schedule is null)
        {
            return null;
        }

        var allPlaces = await context.Places
            .AsNoTracking()
            .Where(p => !p.IsArchived)
            .OrderBy(p => p.Number)
            .Select(p => new PlaceOptionDto(p.Id, p.Number))
            .ToListAsync(cancellationToken);

        return new SchedulePlacesEditDto
        {
            ScheduleId = schedule.Id,
            Version = schedule.Version,
            WorkingDate = schedule.WorkingDate,
            WaiterFullName = schedule.WaiterFullName,
            AllPlaces = allPlaces,
            SelectedPlaceIds = schedule.PlaceIds
        };
    }

    public async Task<Result> UpdateSchedulePlacesAsync(
        int scheduleId,
        IReadOnlyCollection<int> placeIds,
        CancellationToken cancellationToken = default,
        uint? version = null)
    {
        var schedule = await context.Schedules
            .Include(s => s.Places)
            .FirstOrDefaultAsync(s => s.Id == scheduleId, cancellationToken);
        if (schedule is null)
        {
            return Result.NotFound();
        }

        if (version.HasValue)
        {
            context.SetOriginalVersion(schedule, version.Value);
        }

        var distinctIds = placeIds.Distinct().ToList();
        var desiredPlaces = distinctIds.Count == 0
            ? []
            : await context.Places
                .Where(p => !p.IsArchived && distinctIds.Contains(p.Id))
                .ToListAsync(cancellationToken);

        CollectionSyncHelper.SyncManyToMany(schedule.Places, desiredPlaces, p => p.Id);
        schedule.IncrementRevision();

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Графік був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Список столиків був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }

        logger.CatalogOperationCompleted(nameof(Schedule), schedule.Id, "places_updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Schedule)),
            new KeyValuePair<string, object?>("action", "places_updated"));

        return Result.Ok();
    }

    public async Task<IReadOnlyList<PlaceOptionDto>> GetWaiterPlacesForDateAsync(
        string waiterUserId,
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var places = await context.Schedules
            .AsNoTracking()
            .Where(s => s.UserId == waiterUserId && s.WorkingDate == date)
            .Select(s => s.Places
                .Where(p => !p.IsArchived)
                .OrderBy(p => p.Number)
                .Select(p => new PlaceOptionDto(p.Id, p.Number))
                .ToList())
            .FirstOrDefaultAsync(cancellationToken);

        return places ?? [];
    }
}
