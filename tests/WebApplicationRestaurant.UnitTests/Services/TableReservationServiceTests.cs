using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class TableReservationServiceTests(SqliteTestDb db)
{
    private static readonly DateTimeOffset BaseClock = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime FirstSlotLocal = new(2026, 11, 30, 14, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTimeOffset FirstSlotUtc = new(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);

    private TableReservationService CreateService(string timeZoneId = "UTC") =>
        new(db.Context, new FakeRestaurantClock(BaseClock, timeZoneId), NullLogger<TableReservationService>.Instance);

    [Test]
    public async Task BookTableAsync_RejectsConflictingSlotWithinTwoHours()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        await Assert.That(place.IsSuccess).IsTrue();

        var booking1 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlotLocal
        });

        var conflicting = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Петро",
            ReserveTime = FirstSlotLocal.AddHours(1)
        });

        using (Assert.Multiple())
        {
            await Assert.That(booking1.IsSuccess).IsTrue();
            await Assert.That(conflicting.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task BookTableAsync_RejectsPastReservationAndMissingTime()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        await Assert.That(place.IsSuccess).IsTrue();

        var past = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість з минулого",
            ReserveTime = BaseClock.UtcDateTime.AddHours(-1)
        });
        var missing = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Без часу",
            ReserveTime = null
        });

        using (Assert.Multiple())
        {
            await Assert.That(past.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task BookTableAsync_AllowsNonConflictingSlotBeyondTwoHours()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        await Assert.That(place.IsSuccess).IsTrue();

        var booking1 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlotLocal
        });
        var booking2 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Марія",
            ReserveTime = FirstSlotLocal.AddHours(3)
        });

        using (Assert.Multiple())
        {
            await Assert.That(booking1.IsSuccess).IsTrue();
            await Assert.That(booking2.IsSuccess).IsTrue();
        }
    }

    [Test]
    public async Task UpdatePlaceAsync_PreservesExistingReservations()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        await Assert.That(place.IsSuccess).IsTrue();

        var booking = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlotLocal
        });
        await Assert.That(booking.IsSuccess).IsTrue();

        var editDto = await service.GetPlaceForEditAsync(place.Value);
        await Assert.That(editDto).IsNotNull();

        var update = await service.UpdatePlaceAsync(new PlaceEditDto { Id = place.Value, Version = editDto!.Version, Number = 15 });
        var details = await service.GetPlaceDetailsAsync(place.Value);

        await Assert.That(update.IsSuccess).IsTrue();
        await Assert.That(details).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(details!.Number).IsEqualTo(15);
            await Assert.That(details.Reservations.Items).Contains(r => r.Id == booking.Value && r.IsActive);
        }
    }

    [Test]
    public async Task UpdatePlaceAsync_ReturnsConflictWhenClientVersionIsStale()
    {
        var place = new Place { Number = 18, Version = 2u };
        db.Context.Places.Add(place);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var result = await service.UpdatePlaceAsync(new PlaceEditDto { Id = place.Id, Version = 999u, Number = 19 });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
    }

    [Test]
    public async Task CancelReservationAsync_PreservesHistoryAndRejectsDoubleCancel()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        await Assert.That(place.IsSuccess).IsTrue();

        var booking1 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlotLocal
        });
        var booking2 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Марія",
            ReserveTime = FirstSlotLocal.AddHours(3)
        });
        await Assert.That(booking1.IsSuccess).IsTrue();
        await Assert.That(booking2.IsSuccess).IsTrue();

        var firstCancel = await service.CancelReservationAsync(booking1.Value);
        var secondCancel = await service.CancelReservationAsync(booking1.Value);
        var expiredReservation = new Reservation
        {
            PlaceId = place.Value,
            ReserverName = "Минулий",
            ReserveTime = BaseClock.AddHours(-3),
            ReserveEndTime = BaseClock.AddHours(-1),
            IsActive = true,
            CreatedAt = BaseClock.AddDays(-1)
        };
        db.Context.Reservations.Add(expiredReservation);
        await db.Context.SaveChangesAsync();
        var cancelExpired = await service.CancelReservationAsync(expiredReservation.Id);

        var details = await service.GetPlaceDetailsAsync(place.Value);

        await Assert.That(details).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(firstCancel.IsSuccess).IsTrue();
            await Assert.That(firstCancel.Value).IsEqualTo(place.Value);
            await Assert.That(secondCancel.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(cancelExpired.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(details!.ActiveFutureReservationsCount).IsEqualTo(1);
            await Assert.That(details.Reservations.TotalCount).IsEqualTo(3);
            await Assert.That(details.Reservations.Items).Contains(r => r.Id == booking1.Value && !r.IsActive);
            await Assert.That(details.Reservations.Items).Contains(r => r.Id == booking2.Value && r.IsActive);
        }
    }

    [Test]
    public async Task GetPlacesPageAsync_ExcludesArchivedAndExpiredPastReservations()
    {
        var archivedPlace = new Place { Number = 1, IsArchived = true };
        var placeUpcoming = new Place { Number = 2 };
        var placeExpiredOnly = new Place { Number = 3 };
        db.Context.Places.AddRange(archivedPlace, placeUpcoming, placeExpiredOnly);
        await db.Context.SaveChangesAsync();

        db.Context.Reservations.AddRange(
            // Expired past reservation (ended 1 hour ago) -> must NOT count as active or next
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Минулий", ReserveTime = BaseClock.AddHours(-3), ReserveEndTime = BaseClock.AddHours(-1), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            // Cancelled upcoming -> ignored
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Скасований", ReserveTime = BaseClock.AddHours(1), ReserveEndTime = BaseClock.AddHours(3), IsActive = false, CreatedAt = BaseClock.AddDays(-1) },
            // Active upcoming
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Найближчий", ReserveTime = BaseClock.AddHours(3), ReserveEndTime = BaseClock.AddHours(5), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Пізніший", ReserveTime = BaseClock.AddHours(6), ReserveEndTime = BaseClock.AddHours(8), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            // Place 3: only expired past reservation -> 0 active, null next
            new Reservation { PlaceId = placeExpiredOnly.Id, ReserverName = "Старий", ReserveTime = BaseClock.AddHours(-5), ReserveEndTime = BaseClock.AddHours(-3), IsActive = true, CreatedAt = BaseClock.AddDays(-1) });
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var page = await service.GetPlacesPageAsync(1, 10);

        using (Assert.Multiple())
        {
            await Assert.That(page.TotalCount).IsEqualTo(2);
            await Assert.That(page.Items[0].Number).IsEqualTo(2);
            await Assert.That(page.Items[0].ActiveReservationsCount).IsEqualTo(2);
            await Assert.That(page.Items[0].NextReserveTime).IsEqualTo(BaseClock.AddHours(3));
            await Assert.That(page.Items[0].NextReserverName).IsEqualTo("Найближчий");

            await Assert.That(page.Items[1].Number).IsEqualTo(3);
            await Assert.That(page.Items[1].ActiveReservationsCount).IsEqualTo(0);
            await Assert.That(page.Items[1].NextReserveTime).IsNull();
            await Assert.That(page.Items[1].NextReserverName).IsNull();
        }
    }

    [Test]
    public async Task ArchiveOrDeletePlaceAsync_BlocksWhenOpenOrderOrActiveFutureReservationExists()
    {
        var waiter = new User { Id = "w-order", UserName = "worder", Name = "Максим", Surname = "Коваль" };
        var placeWithOpenOrder = new Place { Number = 31 };
        var placeWithClosedOrder = new Place { Number = 32 };
        var placeWithActiveBooking = new Place { Number = 33 };
        var freePlace = new Place { Number = 34 };
        db.Context.AddRange(waiter, placeWithOpenOrder, placeWithClosedOrder, placeWithActiveBooking, freePlace);
        await db.Context.SaveChangesAsync();

        var openOrder = new Order { CreateTime = BaseClock, PlaceId = placeWithOpenOrder.Id, UserId = waiter.Id, Status = CustomerOrderStatus.Open };
        var closedOrder = new Order { CreateTime = BaseClock, PlaceId = placeWithClosedOrder.Id, UserId = waiter.Id, Status = CustomerOrderStatus.Closed };
        db.Context.Orders.AddRange(openOrder, closedOrder);
        db.Context.Entry(closedOrder).Property(o => o.FinishTime).CurrentValue = BaseClock.AddMinutes(30);
        db.Context.Reservations.Add(
            new Reservation { PlaceId = placeWithActiveBooking.Id, ReserverName = "Андрій", ReserveTime = FirstSlotUtc, ReserveEndTime = FirstSlotUtc.AddHours(2), ReserveBlockedUntil = FirstSlotUtc.AddMinutes(135), IsActive = true, CreatedAt = BaseClock });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var openOrderReject = await service.ArchiveOrDeletePlaceAsync(placeWithOpenOrder.Id);
        var activeBookingReject = await service.ArchiveOrDeletePlaceAsync(placeWithActiveBooking.Id);
        var archiveClosed = await service.ArchiveOrDeletePlaceAsync(placeWithClosedOrder.Id);
        var deleteFree = await service.ArchiveOrDeletePlaceAsync(freePlace.Id);

        var persistedClosed = await db.Context.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeWithClosedOrder.Id);
        var persistedFree = await db.Context.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == freePlace.Id);

        using (Assert.Multiple())
        {
            await Assert.That(openOrderReject.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(activeBookingReject.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(archiveClosed.IsSuccess).IsTrue();
            await Assert.That(persistedClosed!.IsArchived).IsTrue();
            await Assert.That(deleteFree.IsSuccess).IsTrue();
            await Assert.That(persistedFree).IsNull();
        }
    }

    [Test]
    public async Task BookTableAsync_EnforcesCleaningBufferHalfOpenIntervalAndConvertsRestaurantTimeZoneToUtc()
    {
        var service = CreateService("Europe/Kyiv");
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 42 });
        await Assert.That(place.IsSuccess).IsTrue();

        // 16:00 Kyiv (UTC+2 in November) == 14:00Z, blocked until 16:15Z (120m + 15m buffer)
        var kyivSlot = new DateTime(2026, 11, 30, 16, 0, 0, DateTimeKind.Unspecified);
        var baseBooking = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "  Олена  ",
            ReserveTime = kyivSlot
        });
        await Assert.That(baseBooking.IsSuccess).IsTrue();

        var exactPlusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +2г",
            ReserveTime = kyivSlot.AddHours(2)
        });
        var insideBuffer = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +2г14хв",
            ReserveTime = kyivSlot.AddMinutes(134)
        });
        var exactMinusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість -2г",
            ReserveTime = kyivSlot.AddHours(-2)
        });
        var exactBeforeBuffer = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість -2г15хв",
            ReserveTime = kyivSlot.AddMinutes(-135)
        });
        var exactAtBlockedEnd = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +2г15хв",
            ReserveTime = kyivSlot.AddMinutes(135)
        });

        var persisted = await db.Context.Reservations.AsNoTracking().SingleAsync(r => r.Id == baseBooking.Value);
        using (Assert.Multiple())
        {
            await Assert.That(persisted.ReserverName).IsEqualTo("Олена");
            await Assert.That(persisted.ReserveTime).IsEqualTo(FirstSlotUtc);
            await Assert.That(persisted.ReserveEndTime).IsEqualTo(FirstSlotUtc.AddHours(2));
            await Assert.That(persisted.ReserveBlockedUntil).IsEqualTo(FirstSlotUtc.AddMinutes(135));
            await Assert.That(persisted.ReserveTime.Offset).IsEqualTo(TimeSpan.Zero);
            await Assert.That(exactPlusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(insideBuffer.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(exactMinusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(exactBeforeBuffer.IsSuccess).IsTrue();
            await Assert.That(exactAtBlockedEnd.IsSuccess).IsTrue();
        }
    }

    [Test]
    public async Task BookTableAsync_WithZeroBuffer_AllowsBackToBackSlotAndRecordsAuditActors()
    {
        var waiter = new User { Id = "waiter-audit", UserName = "waudit", Name = "Олег", Surname = "Аудит" };
        db.Context.Users.Add(waiter);
        await db.Context.SaveChangesAsync();

        var options = Microsoft.Extensions.Options.Options.Create(new ReservationOptions
        {
            ReservationDurationMinutes = 120,
            ReservationBufferMinutes = 0
        });
        var service = new TableReservationService(
            db.Context,
            new FakeRestaurantClock(BaseClock, "UTC"),
            NullLogger<TableReservationService>.Instance,
            options);

        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 55 });
        var first = await service.BookTableAsync(
            new CreateReservationDto { PlaceId = place.Value, ReserverName = "Перший", ReserveTime = FirstSlotLocal },
            waiter.Id);
        var backToBack = await service.BookTableAsync(
            new CreateReservationDto { PlaceId = place.Value, ReserverName = "Другий", ReserveTime = FirstSlotLocal.AddHours(2) },
            waiter.Id);

        var cancelled = await service.CancelReservationAsync(first.Value, waiter.Id);
        var persistedFirst = await db.Context.Reservations.AsNoTracking().SingleAsync(r => r.Id == first.Value);

        using (Assert.Multiple())
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(backToBack.IsSuccess).IsTrue();
            await Assert.That(cancelled.IsSuccess).IsTrue();
            await Assert.That(persistedFirst.ReserveBlockedUntil).IsEqualTo(persistedFirst.ReserveEndTime);
            await Assert.That(persistedFirst.CreatedByUserId).IsEqualTo(waiter.Id);
            await Assert.That(persistedFirst.CancelledByUserId).IsEqualTo(waiter.Id);
            await Assert.That(persistedFirst.CancelledAt).IsEqualTo(BaseClock);
        }
    }

    [Test]
    public async Task CancelReservationAsync_ReturnsNotFoundForMissingAndConflictOnConcurrencyException()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 44 });
        await Assert.That(place.IsSuccess).IsTrue();

        var booking = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Світлана",
            ReserveTime = FirstSlotLocal
        });
        await Assert.That(booking.IsSuccess).IsTrue();

        var missingResult = await service.CancelReservationAsync(9999);

        db.FailNextSaveWithConcurrencyException();
        var conflictResult = await service.CancelReservationAsync(booking.Value);
        var persisted = await db.Context.Reservations.AsNoTracking().SingleAsync(r => r.Id == booking.Value);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(conflictResult.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(persisted.IsActive).IsTrue();
        }
    }
}
