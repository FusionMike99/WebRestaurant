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
    private static readonly DateTimeOffset FirstSlot = new(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);

    private TableReservationService CreateService() =>
        new(db.Context, new FakeTimeProvider(BaseClock), NullLogger<TableReservationService>.Instance);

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
            ReserveTime = FirstSlot
        });

        // Conflicting booking within 2 hours must be rejected
        var conflicting = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Петро",
            ReserveTime = FirstSlot.AddHours(1)
        });

        using (Assert.Multiple())
        {
            await Assert.That(booking1.IsSuccess).IsTrue();
            await Assert.That(conflicting.Status).IsEqualTo(ResultStatus.ValidationError);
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
            ReserveTime = FirstSlot
        });
        var booking2 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Марія",
            ReserveTime = FirstSlot.AddHours(3)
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
            ReserveTime = FirstSlot
        });
        await Assert.That(booking.IsSuccess).IsTrue();

        // Editing place number must NOT wipe reservations
        var update = await service.UpdatePlaceAsync(new PlaceEditDto { Id = place.Value, Number = 15 });
        var details = await service.GetPlaceDetailsAsync(place.Value);

        await Assert.That(update.IsSuccess).IsTrue();
        await Assert.That(details).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(details!.Number).IsEqualTo(15);
            await Assert.That(details.Reservations).Contains(r => r.Id == booking.Value && r.IsActive);
        }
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
            ReserveTime = FirstSlot
        });
        var booking2 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Марія",
            ReserveTime = FirstSlot.AddHours(3)
        });
        await Assert.That(booking1.IsSuccess).IsTrue();
        await Assert.That(booking2.IsSuccess).IsTrue();

        var firstCancel = await service.CancelReservationAsync(booking1.Value);
        var secondCancel = await service.CancelReservationAsync(booking1.Value);
        var details = await service.GetPlaceDetailsAsync(place.Value);

        await Assert.That(details).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(firstCancel.IsSuccess).IsTrue();
            await Assert.That(secondCancel.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(details!.Reservations).Count().IsEqualTo(2);
            await Assert.That(details.Reservations).Contains(r => r.Id == booking1.Value && !r.IsActive);
            await Assert.That(details.Reservations).Contains(r => r.Id == booking2.Value && r.IsActive);
        }
    }

    [Test]
    public async Task GetPlacesPageAsync_ReturnsEmptyPageWhenNoPlacesExist()
    {
        var service = CreateService();

        var page = await service.GetPlacesPageAsync(1, 10);

        using (Assert.Multiple())
        {
            await Assert.That(page.TotalCount).IsEqualTo(0);
            await Assert.That(page.Items).IsEmpty();
        }
    }

    [Test]
    public async Task GetPlacesPageAsync_ExcludesArchivedAndSelectsUpcomingOrEarliestPastActiveReservation()
    {
        var archivedPlace = new Place { Number = 1, IsArchived = true };
        var placeUpcoming = new Place { Number = 2 };
        var placePastOnly = new Place { Number = 3 };
        var placeNoActive = new Place { Number = 4 };
        db.Context.Places.AddRange(archivedPlace, placeUpcoming, placePastOnly, placeNoActive);
        await db.Context.SaveChangesAsync();

        db.Context.Reservations.AddRange(
            // Place 2: past active + cancelled earlier upcoming + upcoming active + later active
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Минулий", ReserveTime = BaseClock.AddHours(-2), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Скасований", ReserveTime = BaseClock.AddHours(1), IsActive = false, CreatedAt = BaseClock.AddDays(-1) },
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Найближчий", ReserveTime = BaseClock.AddHours(3), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            new Reservation { PlaceId = placeUpcoming.Id, ReserverName = "Пізніший", ReserveTime = BaseClock.AddHours(6), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            // Place 3: only past active reservations -> fallback selects earliest active past reservation
            new Reservation { PlaceId = placePastOnly.Id, ReserverName = "Пізніший минулий", ReserveTime = BaseClock.AddHours(-1), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            new Reservation { PlaceId = placePastOnly.Id, ReserverName = "Ранній минулий", ReserveTime = BaseClock.AddHours(-4), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            // Place 4: only cancelled reservation -> 0 active, null next
            new Reservation { PlaceId = placeNoActive.Id, ReserverName = "Скасований", ReserveTime = BaseClock.AddHours(2), IsActive = false, CreatedAt = BaseClock.AddDays(-1) });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page1 = await service.GetPlacesPageAsync(1, 2);
        var page2 = await service.GetPlacesPageAsync(2, 2);

        var thirdPlace = await Assert.That(page2.Items).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(p => p.Number).ToArray())
                .IsEquivalentTo([2, 3], CollectionOrdering.Matching);

            await Assert.That(page1.Items[0].ActiveReservationsCount).IsEqualTo(3);
            await Assert.That(page1.Items[0].NextReserveTime).IsEqualTo(BaseClock.AddHours(3));
            await Assert.That(page1.Items[0].NextReserverName).IsEqualTo("Найближчий");

            await Assert.That(page1.Items[1].ActiveReservationsCount).IsEqualTo(2);
            await Assert.That(page1.Items[1].NextReserveTime).IsEqualTo(BaseClock.AddHours(-4));
            await Assert.That(page1.Items[1].NextReserverName).IsEqualTo("Ранній минулий");

            await Assert.That(thirdPlace.Number).IsEqualTo(4);
            await Assert.That(thirdPlace.ActiveReservationsCount).IsEqualTo(0);
            await Assert.That(thirdPlace.NextReserveTime).IsNull();
            await Assert.That(thirdPlace.NextReserverName).IsNull();
        }
    }

    [Test]
    public async Task GetPlacesPageAsync_SelectsReservationAtExactCurrentTimeOverPastReservation()
    {
        var place = new Place { Number = 6 };
        db.Context.Places.Add(place);
        await db.Context.SaveChangesAsync();

        db.Context.Reservations.AddRange(
            new Reservation { PlaceId = place.Id, ReserverName = "Минулий", ReserveTime = BaseClock.AddHours(-1), IsActive = true, CreatedAt = BaseClock.AddDays(-1) },
            new Reservation { PlaceId = place.Id, ReserverName = "Рівно зараз", ReserveTime = BaseClock, IsActive = true, CreatedAt = BaseClock.AddDays(-1) });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page = await service.GetPlacesPageAsync(1, 10);
        var item = await Assert.That(page.Items).HasSingleItem();

        using (Assert.Multiple())
        {
            await Assert.That(item.ActiveReservationsCount).IsEqualTo(2);
            await Assert.That(item.NextReserveTime).IsEqualTo(BaseClock);
            await Assert.That(item.NextReserverName).IsEqualTo("Рівно зараз");
        }
    }

    [Test]
    public async Task GetAvailablePlacesForOrderAsync_ExcludesArchivedAndOrdersByNumber()
    {
        db.Context.Places.AddRange(
            new Place { Number = 12 },
            new Place { Number = 1, IsArchived = true },
            new Place { Number = 4 },
            new Place { Number = 8 });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var places = await service.GetAvailablePlacesForOrderAsync();

        await Assert.That(places.Select(p => p.Number).ToArray())
            .IsEquivalentTo([4, 8, 12], CollectionOrdering.Matching);
    }

    [Test]
    public async Task GetPlaceDetailsAsync_And_GetPlaceForEditAsync_ReturnNullForMissingOrArchived()
    {
        var active = new Place { Number = 7 };
        var archived = new Place { Number = 8, IsArchived = true };
        db.Context.Places.AddRange(active, archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingDetails = await service.GetPlaceDetailsAsync(9999);
        var archivedDetails = await service.GetPlaceDetailsAsync(archived.Id);
        var activeEdit = await service.GetPlaceForEditAsync(active.Id);
        var missingEdit = await service.GetPlaceForEditAsync(9999);
        var archivedEdit = await service.GetPlaceForEditAsync(archived.Id);

        await Assert.That(activeEdit).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missingDetails).IsNull();
            await Assert.That(archivedDetails).IsNull();
            await Assert.That(activeEdit!.Id).IsEqualTo(active.Id);
            await Assert.That(activeEdit.Number).IsEqualTo(7);
            await Assert.That(missingEdit).IsNull();
            await Assert.That(archivedEdit).IsNull();
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(-3)]
    public async Task CreatePlaceAsync_RejectsNonPositiveNumber(int invalidNumber)
    {
        var service = CreateService();

        var result = await service.CreatePlaceAsync(new PlaceEditDto { Number = invalidNumber });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreatePlaceAsync_RejectsDuplicateNumber()
    {
        var service = CreateService();
        var first = await service.CreatePlaceAsync(new PlaceEditDto { Number = 9 });
        var duplicate = await service.CreatePlaceAsync(new PlaceEditDto { Number = 9 });

        using (Assert.Multiple())
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(-5)]
    public async Task UpdatePlaceAsync_RejectsNonPositiveNumber(int invalidNumber)
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 4 });
        await Assert.That(place.IsSuccess).IsTrue();

        var result = await service.UpdatePlaceAsync(new PlaceEditDto { Id = place.Value, Number = invalidNumber });
        var persisted = await db.Context.Places.AsNoTracking().SingleAsync(p => p.Id == place.Value);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.Number).IsEqualTo(4);
        }
    }

    [Test]
    public async Task UpdatePlaceAsync_ReturnsNotFoundForMissingOrArchivedPlace()
    {
        var archived = new Place { Number = 20, IsArchived = true };
        db.Context.Places.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missing = await service.UpdatePlaceAsync(new PlaceEditDto { Id = 9999, Number = 21 });
        var archivedResult = await service.UpdatePlaceAsync(new PlaceEditDto { Id = archived.Id, Number = 22 });

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task UpdatePlaceAsync_RejectsDuplicateNumberOfAnotherPlaceAndAllowsSelfUpdate()
    {
        var service = CreateService();
        var p1 = await service.CreatePlaceAsync(new PlaceEditDto { Number = 10 });
        var p2 = await service.CreatePlaceAsync(new PlaceEditDto { Number = 11 });
        await Assert.That(p1.IsSuccess).IsTrue();
        await Assert.That(p2.IsSuccess).IsTrue();

        var duplicate = await service.UpdatePlaceAsync(new PlaceEditDto { Id = p2.Value, Number = 10 });
        var selfUpdate = await service.UpdatePlaceAsync(new PlaceEditDto { Id = p2.Value, Number = 11 });
        var persisted = await db.Context.Places.AsNoTracking().SingleAsync(p => p.Id == p2.Value);

        using (Assert.Multiple())
        {
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(selfUpdate.IsSuccess).IsTrue();
            await Assert.That(persisted.Number).IsEqualTo(11);
        }
    }

    [Test]
    public async Task UpdatePlaceAsync_ReturnsConflictOnConcurrencyException()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        await Assert.That(place.IsSuccess).IsTrue();

        db.FailNextSaveWithConcurrencyException();
        var result = await service.UpdatePlaceAsync(new PlaceEditDto { Id = place.Value, Number = 55 });
        var persisted = await db.Context.Places.AsNoTracking().SingleAsync(p => p.Id == place.Value);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(result.Errors).IsNotEmpty();
            await Assert.That(persisted.Number).IsEqualTo(5);
        }
    }

    [Test]
    public async Task ArchiveOrDeletePlaceAsync_ReturnsNotFoundForMissingOrArchivedPlace()
    {
        var archived = new Place { Number = 30, IsArchived = true };
        db.Context.Places.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missing = await service.ArchiveOrDeletePlaceAsync(9999);
        var archivedResult = await service.ArchiveOrDeletePlaceAsync(archived.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task ArchiveOrDeletePlaceAsync_ArchivesWhenReferencedByOrder()
    {
        var waiter = new User { Id = "w-order", UserName = "worder", Name = "Максим", Surname = "Коваль" };
        var place = new Place { Number = 31 };
        db.Context.AddRange(waiter, place);
        await db.Context.SaveChangesAsync();

        db.Context.Orders.Add(new Order
        {
            CreateTime = BaseClock,
            PlaceId = place.Id,
            UserId = waiter.Id,
            Amount = 100m,
            Status = CustomerOrderStatus.Open
        });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.ArchiveOrDeletePlaceAsync(place.Id);
        var persisted = await db.Context.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == place.Id);

        await Assert.That(persisted).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted!.IsArchived).IsTrue();
        }
    }

    [Test]
    public async Task ArchiveOrDeletePlaceAsync_ArchivesWhenReferencedByReservationAndHardDeletesWhenUnreferenced()
    {
        var service = CreateService();
        var reservedPlace = await service.CreatePlaceAsync(new PlaceEditDto { Number = 32 });
        var freePlace = await service.CreatePlaceAsync(new PlaceEditDto { Number = 33 });
        await Assert.That(reservedPlace.IsSuccess).IsTrue();
        await Assert.That(freePlace.IsSuccess).IsTrue();

        var booking = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = reservedPlace.Value,
            ReserverName = "Андрій",
            ReserveTime = FirstSlot
        });
        await Assert.That(booking.IsSuccess).IsTrue();

        var archiveResult = await service.ArchiveOrDeletePlaceAsync(reservedPlace.Value);
        var deleteResult = await service.ArchiveOrDeletePlaceAsync(freePlace.Value);

        var persistedReserved = await db.Context.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == reservedPlace.Value);
        var persistedFree = await db.Context.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == freePlace.Value);

        await Assert.That(persistedReserved).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(archiveResult.IsSuccess).IsTrue();
            await Assert.That(persistedReserved!.IsArchived).IsTrue();
            await Assert.That(deleteResult.IsSuccess).IsTrue();
            await Assert.That(persistedFree).IsNull();
        }
    }

    [Test]
    public async Task BookTableAsync_RejectsBlankReserverNameAndReturnsNotFoundForMissingOrArchivedPlace()
    {
        var active = new Place { Number = 40 };
        var archived = new Place { Number = 41, IsArchived = true };
        db.Context.Places.AddRange(active, archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var blankName = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = active.Id,
            ReserverName = "   ",
            ReserveTime = FirstSlot
        });
        var missingPlace = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = 9999,
            ReserverName = "Ірина",
            ReserveTime = FirstSlot
        });
        var archivedPlace = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = archived.Id,
            ReserverName = "Ірина",
            ReserveTime = FirstSlot
        });
        var reservationCount = await db.Context.Reservations.AsNoTracking().CountAsync();

        using (Assert.Multiple())
        {
            await Assert.That(blankName.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(missingPlace.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedPlace.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(reservationCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task BookTableAsync_AllowsSameSlotOnDifferentPlaces()
    {
        var service = CreateService();
        var place1 = await service.CreatePlaceAsync(new PlaceEditDto { Number = 50 });
        var place2 = await service.CreatePlaceAsync(new PlaceEditDto { Number = 51 });
        await Assert.That(place1.IsSuccess).IsTrue();
        await Assert.That(place2.IsSuccess).IsTrue();

        var booking1 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place1.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlot
        });
        var booking2 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place2.Value,
            ReserverName = "Дмитро",
            ReserveTime = FirstSlot
        });

        var persisted = await db.Context.Reservations
            .AsNoTracking()
            .OrderBy(r => r.PlaceId)
            .ToListAsync();

        using (Assert.Multiple())
        {
            await Assert.That(booking1.IsSuccess).IsTrue();
            await Assert.That(booking2.IsSuccess).IsTrue();
            await Assert.That(persisted).Count().IsEqualTo(2);
            await Assert.That(persisted.Select(r => r.PlaceId).ToArray())
                .IsEquivalentTo([place1.Value, place2.Value], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task BookTableAsync_RejectsNonUtcOffsetConflictingWithExistingUtcSlot()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 52 });
        await Assert.That(place.IsSuccess).IsTrue();

        var utcBooking = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlot // 14:00+00:00
        });
        await Assert.That(utcBooking.IsSuccess).IsTrue();

        var sameInstantPlusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +02:00 рівно",
            ReserveTime = new DateTimeOffset(2026, 11, 30, 16, 0, 0, TimeSpan.FromHours(2)) // 14:00Z
        });
        var upperBoundaryPlusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +02:00 +2г",
            ReserveTime = new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.FromHours(2)) // 16:00Z
        });
        var lowerBoundaryPlusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +02:00 -2г",
            ReserveTime = new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.FromHours(2)) // 12:00Z
        });
        var outsideWindowPlusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +02:00 +2г1хв",
            ReserveTime = new DateTimeOffset(2026, 11, 30, 18, 1, 0, TimeSpan.FromHours(2)) // 16:01Z
        });

        var persistedCount = await db.Context.Reservations.AsNoTracking().CountAsync();

        using (Assert.Multiple())
        {
            await Assert.That(sameInstantPlusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(upperBoundaryPlusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(lowerBoundaryPlusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(outsideWindowPlusTwo.IsSuccess).IsTrue();
            await Assert.That(persistedCount).IsEqualTo(2);
        }
    }

    [Test]
    public async Task BookTableAsync_EnforcesExactTwoHourBoundaryInBothDirections()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 42 });
        await Assert.That(place.IsSuccess).IsTrue();

        var baseBooking = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = FirstSlot
        });
        await Assert.That(baseBooking.IsSuccess).IsTrue();

        var exactPlusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +2г",
            ReserveTime = FirstSlot.AddHours(2)
        });
        var exactMinusTwo = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість -2г",
            ReserveTime = FirstSlot.AddHours(-2)
        });
        var justAfterWindow = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість +2г1хв",
            ReserveTime = FirstSlot.AddHours(2).AddMinutes(1)
        });
        var justBeforeWindow = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Гість -2г1хв",
            ReserveTime = FirstSlot.AddHours(-2).AddMinutes(-1)
        });

        using (Assert.Multiple())
        {
            await Assert.That(exactPlusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(exactMinusTwo.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(justAfterWindow.IsSuccess).IsTrue();
            await Assert.That(justBeforeWindow.IsSuccess).IsTrue();
        }
    }

    [Test]
    public async Task BookTableAsync_IgnoresCancelledSlotNormalizesUtcAndTrimsReserverName()
    {
        var service = CreateService();
        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 43 });
        await Assert.That(place.IsSuccess).IsTrue();

        var initial = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Перший",
            ReserveTime = FirstSlot
        });
        await Assert.That(initial.IsSuccess).IsTrue();
        await Assert.That((await service.CancelReservationAsync(initial.Value)).IsSuccess).IsTrue();

        var localSlot = new DateTimeOffset(2026, 11, 30, 16, 0, 0, TimeSpan.FromHours(2));
        var rebooked = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "  Оксана  ",
            ReserveTime = localSlot
        });
        await Assert.That(rebooked.IsSuccess).IsTrue();

        var persisted = await db.Context.Reservations.AsNoTracking().SingleAsync(r => r.Id == rebooked.Value);
        using (Assert.Multiple())
        {
            await Assert.That(persisted.ReserverName).IsEqualTo("Оксана");
            await Assert.That(persisted.ReserveTime).IsEqualTo(FirstSlot);
            await Assert.That(persisted.ReserveTime.Offset).IsEqualTo(TimeSpan.Zero);
            await Assert.That(persisted.CreatedAt).IsEqualTo(BaseClock);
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
            ReserveTime = FirstSlot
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
            await Assert.That(conflictResult.Errors).IsNotEmpty();
            await Assert.That(persisted.IsActive).IsTrue();
        }
    }
}
