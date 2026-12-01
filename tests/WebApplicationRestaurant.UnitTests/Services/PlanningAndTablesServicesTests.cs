using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.MenuPlanning;
using WebApplicationRestaurant.Application.Services.Scheduling;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;
using Xunit;

namespace WebApplicationRestaurant.UnitTests.Services;

public sealed class PlanningAndTablesServicesTests
{
    [Fact]
    public async Task MenuPlanService_RejectsInvalidRangeAndOverlapOnBothCreateAndEditButAllowsEditingSelf()
    {
        await using var db = new SqliteTestDb();
        var service = new MenuPlanService(db.Context, NullLogger<MenuPlanService>.Instance);

        var invalidRange = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 10),
            PlanEndDate = new DateOnly(2026, 12, 5)
        });
        Assert.Equal(ResultStatus.ValidationError, invalidRange.Status);

        var plan1 = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        });
        Assert.True(plan1.IsSuccess);

        var overlappingCreate = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 7),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });
        Assert.Equal(ResultStatus.ValidationError, overlappingCreate.Status);

        var plan2 = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 8),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });
        Assert.True(plan2.IsSuccess);

        // Editing plan2 to overlap plan1 must fail (regression for missing overlap check on Edit)
        var overlappingEdit = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = plan2.Value,
            PlanStartDate = new DateOnly(2026, 12, 6),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });
        Assert.Equal(ResultStatus.ValidationError, overlappingEdit.Status);

        // Editing plan2 within non-overlapping dates (including same dates) must succeed
        var selfEdit = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = plan2.Value,
            PlanStartDate = new DateOnly(2026, 12, 8),
            PlanEndDate = new DateOnly(2026, 12, 15)
        });
        Assert.True(selfEdit.IsSuccess);
    }

    [Fact]
    public async Task MenuPlanService_UpdateMenuDishesAndGetActiveMenuDishes_ReturnsDishesForDate()
    {
        await using var db = new SqliteTestDb();
        var cat = new Category { Name = "Салати" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(cat, unit);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Цезар", Weight = 250m, Cost = 180m, CategoryId = cat.Id, DishUnitId = unit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        var service = new MenuPlanService(db.Context, NullLogger<MenuPlanService>.Instance);
        var plan = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10)
        });

        var assign = await service.UpdateMenuDishesAsync(plan.Value, [dish.Id]);
        Assert.True(assign.IsSuccess);

        var active = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 5));
        var inactive = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 15));

        Assert.Single(active, d => d.Id == dish.Id);
        Assert.Empty(inactive);
    }

    [Fact]
    public async Task ScheduleService_AllowsEditingSelfAndRejectsDuplicateWithAnotherSchedule()
    {
        await using var db = new SqliteTestDb();
        var waiter = new User { Id = "waiter-1", UserName = "w1", Name = "Іван", Surname = "Петренко" };
        var place1 = new Place { Number = 10 };
        var place2 = new Place { Number = 11 };
        db.Context.AddRange(waiter, place1, place2);
        await db.Context.SaveChangesAsync();

        var service = new ScheduleService(db.Context, NullLogger<ScheduleService>.Instance);

        var day1 = new DateOnly(2026, 12, 1);
        var day2 = new DateOnly(2026, 12, 2);

        var s1 = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day1 });
        var dupCreate = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day1 });
        var s2 = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day2 });

        Assert.True(s1.IsSuccess);
        Assert.Equal(ResultStatus.ValidationError, dupCreate.Status);
        Assert.True(s2.IsSuccess);

        // Regression test: editing the same schedule with unchanged date/user must succeed
        var selfUpdate = await service.UpdateAsync(new ScheduleEditDto { Id = s1.Value, UserId = waiter.Id, WorkingDate = day1 });
        Assert.True(selfUpdate.IsSuccess);

        // Editing s2 to collide with s1 must fail
        var collidingUpdate = await service.UpdateAsync(new ScheduleEditDto { Id = s2.Value, UserId = waiter.Id, WorkingDate = day1 });
        Assert.Equal(ResultStatus.ValidationError, collidingUpdate.Status);

        // Assign places and query waiter places for date
        Assert.True((await service.UpdateSchedulePlacesAsync(s1.Value, [place1.Id, place2.Id])).IsSuccess);
        var assigned = await service.GetWaiterPlacesForDateAsync(waiter.Id, day1);
        Assert.Equal([10, 11], assigned.Select(p => p.Number).ToArray());
    }

    [Fact]
    public async Task TableReservationService_SupportsMultiSlotReservationsHistoryAndDoesNotWipeOnPlaceEdit()
    {
        await using var db = new SqliteTestDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        var service = new TableReservationService(db.Context, clock, NullLogger<TableReservationService>.Instance);

        var place = await service.CreatePlaceAsync(new PlaceEditDto { Number = 5 });
        Assert.True(place.IsSuccess);

        var slot1 = new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);
        var booking1 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Олена",
            ReserveTime = slot1
        });
        Assert.True(booking1.IsSuccess);

        // Conflicting booking within 2 hours must be rejected
        var conflicting = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Петро",
            ReserveTime = slot1.AddHours(1)
        });
        Assert.Equal(ResultStatus.ValidationError, conflicting.Status);

        // Non-conflicting later slot (>2 hours) must succeed
        var booking2 = await service.BookTableAsync(new CreateReservationDto
        {
            PlaceId = place.Value,
            ReserverName = "Марія",
            ReserveTime = slot1.AddHours(3)
        });
        Assert.True(booking2.IsSuccess);

        // Editing place number must NOT wipe reservations
        Assert.True((await service.UpdatePlaceAsync(new PlaceEditDto { Id = place.Value, Number = 15 })).IsSuccess);

        // Cancelling booking1 preserves history and rejects double cancel
        Assert.True((await service.CancelReservationAsync(booking1.Value)).IsSuccess);
        Assert.Equal(ResultStatus.ValidationError, (await service.CancelReservationAsync(booking1.Value)).Status);

        var details = await service.GetPlaceDetailsAsync(place.Value);
        Assert.NotNull(details);
        Assert.Equal(15, details.Number);
        Assert.Equal(2, details.Reservations.Count);
        Assert.Single(details.Reservations, r => r.Id == booking1.Value && !r.IsActive);
        Assert.Single(details.Reservations, r => r.Id == booking2.Value && r.IsActive);
    }
}
