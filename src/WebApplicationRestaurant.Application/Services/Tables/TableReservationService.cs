using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Application.Services.Tables;

public interface ITableReservationService
{
    ReservationOptions GetReservationOptions();
    Task<PagedResult<PlaceListItemDto>> GetPlacesPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PlaceOptionDto>> GetAvailablePlacesForOrderAsync(CancellationToken cancellationToken = default);
    Task<PlaceDetailsDto?> GetPlaceDetailsAsync(int id, int page = 1, int pageSize = PaginationHelper.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<PlaceEditDto?> GetPlaceForEditAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> ArchiveOrDeletePlaceAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> BookTableAsync(CreateReservationDto dto, string? actorUserId = null, CancellationToken cancellationToken = default);
    Task<Result<int>> CancelReservationAsync(int reservationId, string? actorUserId = null, CancellationToken cancellationToken = default);
}

public sealed class TableReservationService(
    IApplicationDbContext context,
    IRestaurantClock clock,
    ILogger<TableReservationService> logger,
    IOptions<ReservationOptions>? reservationOptions = null) : ITableReservationService
{
    private readonly ReservationOptions _options = reservationOptions?.Value ?? new ReservationOptions();

    public ReservationOptions GetReservationOptions() => _options;

    public async Task<PagedResult<PlaceListItemDto>> GetPlacesPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var now = clock.UtcNow;

        var query = context.Places
            .AsNoTracking()
            .Where(p => !p.IsArchived)
            .OrderBy(p => p.Number)
            .ThenBy(p => p.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var places = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(p => new { p.Id, p.Number })
            .ToListAsync(cancellationToken);

        if (places.Count == 0)
        {
            return new PagedResult<PlaceListItemDto>([], normalizedPage, normalizedSize, totalCount);
        }

        var placeIds = places.Select(p => p.Id).ToList();
        var activeReservations = await context.Reservations
            .AsNoTracking()
            .Where(r => placeIds.Contains(r.PlaceId) && r.IsActive && r.ReserveEndTime >= now)
            .Select(r => new { r.Id, r.PlaceId, r.ReserveTime, r.ReserverName })
            .ToListAsync(cancellationToken);

        var statsByPlace = activeReservations
            .GroupBy(r => r.PlaceId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var next = g.OrderBy(r => r.ReserveTime).ThenBy(r => r.Id).First();
                    return (Count: g.Count(), NextReserveTime: (DateTimeOffset?)next.ReserveTime, NextReserverName: (string?)next.ReserverName);
                });

        var items = places.Select(p =>
        {
            if (statsByPlace.TryGetValue(p.Id, out var stats))
            {
                return new PlaceListItemDto(p.Id, p.Number, stats.Count, stats.NextReserveTime, stats.NextReserverName);
            }

            return new PlaceListItemDto(p.Id, p.Number, 0, null, null);
        }).ToList();

        return new PagedResult<PlaceListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<IReadOnlyList<PlaceOptionDto>> GetAvailablePlacesForOrderAsync(CancellationToken cancellationToken = default) =>
        await context.Places
            .AsNoTracking()
            .Where(p => !p.IsArchived)
            .OrderBy(p => p.Number)
            .ThenBy(p => p.Id)
            .Select(p => new PlaceOptionDto(p.Id, p.Number))
            .ToListAsync(cancellationToken);

    public async Task<PlaceDetailsDto?> GetPlaceDetailsAsync(
        int id,
        int page = 1,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var place = await context.Places
            .AsNoTracking()
            .Where(p => p.Id == id && !p.IsArchived)
            .Select(p => new { p.Id, p.Number })
            .FirstOrDefaultAsync(cancellationToken);

        if (place is null)
        {
            return null;
        }

        var now = clock.UtcNow;
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.Reservations
            .AsNoTracking()
            .Where(r => r.PlaceId == place.Id)
            .OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.ReserveTime)
            .ThenByDescending(r => r.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var activeFutureCount = await context.Reservations
            .AsNoTracking()
            .CountAsync(r => r.PlaceId == place.Id && r.IsActive && r.ReserveEndTime >= now, cancellationToken);

        var reservations = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(r => new ReservationListItemDto(
                r.Id,
                r.PlaceId,
                place.Number,
                r.ReserverName,
                r.ReserveTime,
                r.ReserveEndTime,
                r.IsActive,
                r.CreatedAt,
                r.ReserveBlockedUntil))
            .ToListAsync(cancellationToken);

        return new PlaceDetailsDto(
            place.Id,
            place.Number,
            activeFutureCount,
            new PagedResult<ReservationListItemDto>(reservations, normalizedPage, normalizedSize, totalCount));
    }

    public async Task<PlaceEditDto?> GetPlaceForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Places
            .AsNoTracking()
            .Where(p => p.Id == id && !p.IsArchived)
            .Select(p => new PlaceEditDto { Id = p.Id, Version = p.Version, Number = p.Number })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default)
    {
        if (dto.Number <= 0)
        {
            return Result<int>.ValidationError("Номер столика має бути додатним.");
        }

        var duplicateExists = await context.Places.AsNoTracking()
            .AnyAsync(p => !p.IsArchived && p.Number == dto.Number, cancellationToken);
        if (duplicateExists)
        {
            return Result<int>.ValidationError($"Столик №{dto.Number} вже існує.");
        }

        var place = new Place { Number = dto.Number, IsArchived = false };
        context.Places.Add(place);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError($"Столик №{dto.Number} вже існує.");
        }

        logger.CatalogOperationCompleted(nameof(Place), place.Id, "created");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Place)),
            new KeyValuePair<string, object?>("action", "created"));

        return Result<int>.Ok(place.Id);
    }

    public async Task<Result> UpdatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default)
    {
        if (dto.Number <= 0)
        {
            return Result.ValidationError("Номер столика має бути додатним.");
        }

        var place = await context.Places
            .FirstOrDefaultAsync(p => p.Id == dto.Id && !p.IsArchived, cancellationToken);
        if (place is null)
        {
            return Result.NotFound();
        }

        var duplicateExists = await context.Places.AsNoTracking()
            .AnyAsync(p => !p.IsArchived && p.Id != dto.Id && p.Number == dto.Number, cancellationToken);
        if (duplicateExists)
        {
            return Result.ValidationError($"Столик №{dto.Number} вже існує.");
        }

        context.SetOriginalVersion(place, dto.Version);
        place.Number = dto.Number;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Дані столика були змінені іншим користувачем.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.ValidationError($"Столик №{dto.Number} вже існує.");
        }

        logger.CatalogOperationCompleted(nameof(Place), place.Id, "updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Place)),
            new KeyValuePair<string, object?>("action", "updated"));

        return Result.Ok();
    }

    public async Task<Result> ArchiveOrDeletePlaceAsync(int id, CancellationToken cancellationToken = default)
    {
        var place = await context.Places
            .FirstOrDefaultAsync(p => p.Id == id && !p.IsArchived, cancellationToken);
        if (place is null)
        {
            return Result.NotFound();
        }

        var now = clock.UtcNow;
        var hasOpenOrders = await context.Orders.AsNoTracking()
            .AnyAsync(o => o.PlaceId == id && o.Status == CustomerOrderStatus.Open, cancellationToken);
        if (hasOpenOrders)
        {
            return Result.ValidationError("Неможливо видалити столик, поки на ньому є відкриті замовлення.");
        }

        var hasActiveFutureReservations = await context.Reservations.AsNoTracking()
            .AnyAsync(r => r.PlaceId == id && r.IsActive && r.ReserveEndTime >= now, cancellationToken);
        if (hasActiveFutureReservations)
        {
            return Result.ValidationError("Неможливо видалити столик, поки на ньому є активні бронювання.");
        }

        var hasReferences = await context.Orders.AsNoTracking().AnyAsync(o => o.PlaceId == id, cancellationToken)
            || await context.Reservations.AsNoTracking().AnyAsync(r => r.PlaceId == id, cancellationToken)
            || await context.Schedules.AsNoTracking().AnyAsync(s => s.Places.Any(p => p.Id == id), cancellationToken);

        if (hasReferences)
        {
            place.IsArchived = true;
        }
        else
        {
            context.Places.Remove(place);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Дані столика були змінені іншим користувачем.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Столик щойно був використаний у замовленні або бронюванні. Оновіть сторінку та повторіть дію.");
        }

        var op = hasReferences ? "archived" : "deleted";
        logger.CatalogOperationCompleted(nameof(Place), id, op);
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Place)),
            new KeyValuePair<string, object?>("action", op));

        return Result.Ok();
    }

    public async Task<Result<int>> BookTableAsync(
        CreateReservationDto dto,
        string? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        var reserverName = dto.ReserverName.Trim();
        if (string.IsNullOrWhiteSpace(reserverName))
        {
            return Result<int>.ValidationError("Ім'я гостя є обов'язковим.");
        }

        if (!dto.ReserveTime.HasValue)
        {
            return Result<int>.ValidationError("Час бронювання є обов'язковим.");
        }

        var place = await context.Places
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == dto.PlaceId && !p.IsArchived, cancellationToken);
        if (place is null)
        {
            return Result<int>.NotFound("Столик не знайдено.");
        }

        var reserveTimeUtc = clock.ToUtc(dto.ReserveTime.Value);
        if (reserveTimeUtc < clock.UtcNow.AddMinutes(-5))
        {
            return Result<int>.ValidationError("Час бронювання не може бути у минулому.");
        }

        var reserveEndUtc = reserveTimeUtc.Add(_options.Duration);
        var reserveBlockedUntilUtc = reserveEndUtc.Add(_options.BufferDuration);

        // Half-open interval [reserve_time, reserve_blocked_until) matches PostgreSQL GiST tstzrange(..., '[)')
        var hasConflict = await context.Reservations
            .AsNoTracking()
            .AnyAsync(
                r => r.PlaceId == dto.PlaceId
                     && r.IsActive
                     && r.ReserveTime < reserveBlockedUntilUtc
                     && r.ReserveBlockedUntil > reserveTimeUtc,
                cancellationToken);

        if (hasConflict)
        {
            return Result<int>.ValidationError(BuildConflictMessage());
        }

        var reservation = new Reservation
        {
            PlaceId = place.Id,
            ReserverName = reserverName,
            ReserveTime = reserveTimeUtc,
            ReserveEndTime = reserveEndUtc,
            ReserveBlockedUntil = reserveBlockedUntilUtc,
            IsActive = true,
            CreatedAt = clock.UtcNow,
            CreatedByUserId = string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId
        };

        context.Reservations.Add(reservation);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError(BuildConflictMessage());
        }

        logger.TableBooked(reservation.Id, place.Id, place.Number, reservation.ReserveTime, actorUserId ?? "unknown");
        RestaurantTelemetry.TableReservations.Add(1, new KeyValuePair<string, object?>("action", "booked"));

        return Result<int>.Ok(reservation.Id);
    }

    public async Task<Result<int>> CancelReservationAsync(
        int reservationId,
        string? actorUserId = null,
        CancellationToken cancellationToken = default)
    {
        var reservation = await context.Reservations
            .Include(r => r.Place)
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);
        if (reservation is null)
        {
            return Result<int>.NotFound();
        }

        if (!reservation.IsActive)
        {
            return Result<int>.ValidationError("Бронювання вже скасовано.");
        }

        if (reservation.ReserveEndTime < clock.UtcNow)
        {
            return Result<int>.ValidationError("Неможливо скасувати бронювання, термін якого вже минув.");
        }

        reservation.Cancel(string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId, clock.UtcNow);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result<int>.Conflict("Бронювання було змінено іншим користувачем.");
        }

        logger.TableUnbooked(reservation.Id, reservation.PlaceId, reservation.Place.Number, actorUserId ?? "unknown");
        RestaurantTelemetry.TableReservations.Add(1, new KeyValuePair<string, object?>("action", "unbooked"));

        return Result<int>.Ok(reservation.PlaceId);
    }

    private string BuildConflictMessage()
    {
        var durationMinutes = (int)_options.Duration.TotalMinutes;
        var bufferMinutes = (int)_options.BufferDuration.TotalMinutes;
        return bufferMinutes > 0
            ? $"На цей час столик вже заброньовано (слот {durationMinutes} хв + буфер прибирання {bufferMinutes} хв)."
            : $"На цей час столик вже заброньовано (слот {durationMinutes} хв).";
    }
}
