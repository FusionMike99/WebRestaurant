using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Tables;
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
}
