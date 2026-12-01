using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Scheduling;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class ScheduleServiceTests(SqliteTestDb db)
{
    private ScheduleService CreateService() =>
        new(db.Context, NullLogger<ScheduleService>.Instance);

    private async Task<(User Waiter, Place Place1, Place Place2)> SeedWaiterAndPlacesAsync()
    {
        var waiter = new User { Id = "waiter-1", UserName = "w1", Name = "Іван", Surname = "Петренко" };
        var place1 = new Place { Number = 10 };
        var place2 = new Place { Number = 11 };
        db.Context.AddRange(waiter, place1, place2);
        await db.Context.SaveChangesAsync();
        return (waiter, place1, place2);
    }

    [Test]
    public async Task CreateAsync_RejectsDuplicateScheduleForSameWaiterAndDate()
    {
        var (waiter, _, _) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();
        var day = new DateOnly(2026, 12, 1);

        var first = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day });
        var duplicate = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day });

        using (Assert.Multiple())
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task UpdateAsync_AllowsEditingSelfWithUnchangedDateAndUser()
    {
        var (waiter, _, _) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();
        var day = new DateOnly(2026, 12, 1);
        var created = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day });
        await Assert.That(created.IsSuccess).IsTrue();

        // Regression test: editing the same schedule with unchanged date/user must succeed
        var selfUpdate = await service.UpdateAsync(new ScheduleEditDto { Id = created.Value, UserId = waiter.Id, WorkingDate = day });

        await Assert.That(selfUpdate.IsSuccess).IsTrue();
    }

    [Test]
    public async Task UpdateAsync_RejectsCollidingWithAnotherSchedule()
    {
        var (waiter, _, _) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();
        var day1 = new DateOnly(2026, 12, 1);
        var day2 = new DateOnly(2026, 12, 2);
        var s1 = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day1 });
        var s2 = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day2 });
        await Assert.That(s1.IsSuccess).IsTrue();
        await Assert.That(s2.IsSuccess).IsTrue();

        // Editing s2 to collide with s1 must fail
        var collidingUpdate = await service.UpdateAsync(new ScheduleEditDto { Id = s2.Value, UserId = waiter.Id, WorkingDate = day1 });

        await Assert.That(collidingUpdate.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task UpdateSchedulePlacesAsync_AssignsPlacesQueryableByWaiterAndDate()
    {
        var (waiter, place1, place2) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();
        var day = new DateOnly(2026, 12, 1);
        var schedule = await service.CreateAsync(new ScheduleEditDto { UserId = waiter.Id, WorkingDate = day });
        await Assert.That(schedule.IsSuccess).IsTrue();

        var assignResult = await service.UpdateSchedulePlacesAsync(schedule.Value, [place1.Id, place2.Id]);
        var assigned = await service.GetWaiterPlacesForDateAsync(waiter.Id, day);

        using (Assert.Multiple())
        {
            await Assert.That(assignResult.IsSuccess).IsTrue();
            await Assert.That(assigned.Select(p => p.Number).ToArray()).IsEquivalentTo([10, 11]);
        }
    }
}
