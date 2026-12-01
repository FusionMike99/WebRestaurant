using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Services.Tables;

public interface ITableReservationService
{
    Task<PagedResult<PlaceListItemDto>> GetPlacesPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PlaceOptionDto>> GetAvailablePlacesForOrderAsync(CancellationToken cancellationToken = default);
    Task<PlaceDetailsDto?> GetPlaceDetailsAsync(int id, CancellationToken cancellationToken = default);
    Task<PlaceEditDto?> GetPlaceForEditAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> ArchiveOrDeletePlaceAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> BookTableAsync(CreateReservationDto dto, CancellationToken cancellationToken = default);
    Task<Result> CancelReservationAsync(int reservationId, CancellationToken cancellationToken = default);
}

public sealed class TableReservationService(
    IApplicationDbContext context,
    TimeProvider timeProvider,
    ILogger<TableReservationService> logger) : ITableReservationService
{
    public async Task<PagedResult<PlaceListItemDto>> GetPlacesPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var now = timeProvider.GetUtcNow();

        var query = context.Places
            .AsNoTracking()
            .Where(p => !p.IsArchived)
            .OrderBy(p => p.Number);

        var totalCount = await query.CountAsync(cancellationToken);
        var places = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(p => new { p.Id, p.Number })
            .ToListAsync(cancellationToken);

        var placeIds = places.Select(p => p.Id).ToList();
        var activeReservations = placeIds.Count == 0
            ? []
            : await context.Reservations
                .AsNoTracking()
                .Where(r => placeIds.Contains(r.PlaceId) && r.IsActive)
                .OrderBy(r => r.ReserveTime)
                .Select(r => new { r.PlaceId, r.ReserveTime, r.ReserverName })
                .ToListAsync(cancellationToken);

        var reservationsByPlace = activeReservations
            .GroupBy(r => r.PlaceId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var items = places.Select(p =>
        {
            var placeReservations = reservationsByPlace.GetValueOrDefault(p.Id, []);
            var upcoming = placeReservations.FirstOrDefault(r => r.ReserveTime >= now)
                ?? placeReservations.FirstOrDefault();
            return new PlaceListItemDto(
                p.Id,
                p.Number,
                placeReservations.Count,
                upcoming?.ReserveTime,
                upcoming?.ReserverName);
        }).ToList();

        return new PagedResult<PlaceListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<IReadOnlyList<PlaceOptionDto>> GetAvailablePlacesForOrderAsync(CancellationToken cancellationToken = default) =>
        await context.Places
            .AsNoTracking()
            .Where(p => !p.IsArchived)
            .OrderBy(p => p.Number)
            .Select(p => new PlaceOptionDto(p.Id, p.Number))
            .ToListAsync(cancellationToken);

    public async Task<PlaceDetailsDto?> GetPlaceDetailsAsync(int id, CancellationToken cancellationToken = default)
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

        var reservations = await context.Reservations
            .AsNoTracking()
            .Where(r => r.PlaceId == place.Id)
            .OrderByDescending(r => r.IsActive)
            .ThenBy(r => r.ReserveTime)
            .Select(r => new ReservationListItemDto(
                r.Id,
                r.PlaceId,
                place.Number,
                r.ReserverName,
                r.ReserveTime,
                r.IsActive,
                r.CreatedAt))
            .ToListAsync(cancellationToken);

        return new PlaceDetailsDto(place.Id, place.Number, reservations);
    }

    public async Task<PlaceEditDto?> GetPlaceForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Places
            .AsNoTracking()
            .Where(p => p.Id == id && !p.IsArchived)
            .Select(p => new PlaceEditDto { Id = p.Id, Number = p.Number })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreatePlaceAsync(PlaceEditDto dto, CancellationToken cancellationToken = default)
    {
        if (dto.Number <= 0)
        {
            return Result<int>.ValidationError("Номер столика має бути додатним.");
        }

        var duplicateExists = await context.Places.AsNoTracking()
            .AnyAsync(p => p.Number == dto.Number, cancellationToken);
        if (duplicateExists)
        {
            return Result<int>.ValidationError($"Столик №{dto.Number} вже існує.");
        }

        var place = new Place { Number = dto.Number, IsArchived = false };
        context.Places.Add(place);
        await context.SaveChangesAsync(cancellationToken);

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
            .AnyAsync(p => p.Id != dto.Id && p.Number == dto.Number, cancellationToken);
        if (duplicateExists)
        {
            return Result.ValidationError($"Столик №{dto.Number} вже існує.");
        }

        place.Number = dto.Number;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Conflict("Дані столика були змінені іншим користувачем.");
        }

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

        var hasReferences = await context.Orders.AsNoTracking().AnyAsync(o => o.PlaceId == id, cancellationToken)
            || await context.Reservations.AsNoTracking().AnyAsync(r => r.PlaceId == id, cancellationToken);

        if (hasReferences)
        {
            place.IsArchived = true;
        }
        else
        {
            context.Places.Remove(place);
        }

        await context.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<int>> BookTableAsync(CreateReservationDto dto, CancellationToken cancellationToken = default)
    {
        var reserverName = dto.ReserverName.Trim();
        if (string.IsNullOrWhiteSpace(reserverName))
        {
            return Result<int>.ValidationError("Ім'я гостя є обов'язковим.");
        }

        var place = await context.Places
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == dto.PlaceId && !p.IsArchived, cancellationToken);
        if (place is null)
        {
            return Result<int>.NotFound("Столик не знайдено.");
        }

        var reserveTimeUtc = dto.ReserveTime.ToUniversalTime();
        var windowStart = reserveTimeUtc.AddHours(-2);
        var windowEnd = reserveTimeUtc.AddHours(2);

        var hasConflict = await context.Reservations
            .AsNoTracking()
            .AnyAsync(
                r => r.PlaceId == dto.PlaceId
                     && r.IsActive
                     && r.ReserveTime >= windowStart
                     && r.ReserveTime <= windowEnd,
                cancellationToken);

        if (hasConflict)
        {
            return Result<int>.ValidationError("На цей час столик вже заброньовано (конфлікт у межах 2 годин).");
        }

        var reservation = new Reservation
        {
            PlaceId = place.Id,
            ReserverName = reserverName,
            ReserveTime = reserveTimeUtc,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow()
        };

        context.Reservations.Add(reservation);
        await context.SaveChangesAsync(cancellationToken);

        logger.TableBooked(reservation.Id, place.Id, place.Number, reservation.ReserveTime);
        RestaurantTelemetry.TableReservations.Add(1, new KeyValuePair<string, object?>("action", "booked"));

        return Result<int>.Ok(reservation.Id);
    }

    public async Task<Result> CancelReservationAsync(int reservationId, CancellationToken cancellationToken = default)
    {
        var reservation = await context.Reservations
            .Include(r => r.Place)
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);
        if (reservation is null)
        {
            return Result.NotFound();
        }

        if (!reservation.IsActive)
        {
            return Result.ValidationError("Бронювання вже скасовано.");
        }

        reservation.Cancel();

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Conflict("Бронювання було змінено іншим користувачем.");
        }

        logger.TableUnbooked(reservation.Id, reservation.PlaceId, reservation.Place.Number);
        RestaurantTelemetry.TableReservations.Add(1, new KeyValuePair<string, object?>("action", "unbooked"));

        return Result.Ok();
    }
}
