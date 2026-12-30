using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Scheduling;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class ScheduleServiceTests(SqliteTestDb db)
{
    private readonly FakeWaiterChecker _waiterChecker = new(["waiter-1", "waiter-2"]);

    private ScheduleService CreateService() =>
        new(db.Context, _waiterChecker, NullLogger<ScheduleService>.Instance);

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
        var persisted = await db.Context.Schedules.AsNoTracking().SingleAsync(s => s.Id == s2.Value);

        using (Assert.Multiple())
        {
            await Assert.That(collidingUpdate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.UserId).IsEqualTo(waiter.Id);
            await Assert.That(persisted.WorkingDate).IsEqualTo(day2);
        }
    }

    [Test]
    public async Task UpdateAsync_PersistsUpdatedWorkingDateAndUser()
    {
        var (waiter1, _, _) = await SeedWaiterAndPlacesAsync();
        var waiter2 = new User { Id = "waiter-2", UserName = "w2", Name = "Олег", Surname = "Антонов" };
        db.Context.Users.Add(waiter2);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var created = await service.CreateAsync(new ScheduleEditDto
        {
            UserId = waiter1.Id,
            WorkingDate = new DateOnly(2026, 12, 1)
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var updatedDate = new DateOnly(2026, 12, 3);
        var updateResult = await service.UpdateAsync(new ScheduleEditDto
        {
            Id = created.Value,
            UserId = waiter2.Id,
            WorkingDate = updatedDate
        });
        var persisted = await db.Context.Schedules.AsNoTracking().SingleAsync(s => s.Id == created.Value);

        using (Assert.Multiple())
        {
            await Assert.That(updateResult.IsSuccess).IsTrue();
            await Assert.That(persisted.UserId).IsEqualTo(waiter2.Id);
            await Assert.That(persisted.WorkingDate).IsEqualTo(updatedDate);
        }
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
            await Assert.That(assigned.Select(p => p.Number).ToArray())
                .IsEquivalentTo([10, 11], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetPageAsync_OrdersByDateDescendingThenSurnameAndCountsOnlyActivePlaces()
    {
        var (waiterPetrenko, place1, _) = await SeedWaiterAndPlacesAsync();
        var waiterAntonov = new User { Id = "waiter-2", UserName = "w2", Name = "Олег", Surname = "Антонов" };
        var archivedPlace = new Place { Number = 99, IsArchived = true };
        db.Context.AddRange(waiterAntonov, archivedPlace);
        await db.Context.SaveChangesAsync();

        var sOld = new Schedule { UserId = waiterPetrenko.Id, WorkingDate = new DateOnly(2026, 12, 1) };
        var sNewPetrenko = new Schedule
        {
            UserId = waiterPetrenko.Id,
            WorkingDate = new DateOnly(2026, 12, 5),
            Places = [place1, archivedPlace]
        };
        var sNewAntonov = new Schedule { UserId = waiterAntonov.Id, WorkingDate = new DateOnly(2026, 12, 5) };
        db.Context.Schedules.AddRange(sOld, sNewPetrenko, sNewAntonov);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page1 = await service.GetPageAsync(1, 2);
        var page2 = await service.GetPageAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(s => s.Id).ToArray())
                .IsEquivalentTo([sNewAntonov.Id, sNewPetrenko.Id], CollectionOrdering.Matching);
            await Assert.That(page1.Items[0].WaiterFullName).IsEqualTo("Олег Антонов");
            await Assert.That(page1.Items[1].WaiterFullName).IsEqualTo("Іван Петренко");
            await Assert.That(page1.Items[1].PlacesCount).IsEqualTo(1);
            await Assert.That(page2.Items.Select(s => s.Id).ToArray())
                .IsEquivalentTo([sOld.Id], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetDetailsAsync_ExcludesArchivedPlacesOrdersByNumberAndReturnsNullWhenMissing()
    {
        var (waiter, place10, place11) = await SeedWaiterAndPlacesAsync();
        var place3 = new Place { Number = 3 };
        var archivedPlace = new Place { Number = 1, IsArchived = true };
        var schedule = new Schedule
        {
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 4),
            Places = [place11, place3, place10, archivedPlace]
        };
        db.Context.AddRange(place3, archivedPlace, schedule);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var details = await service.GetDetailsAsync(schedule.Id);
        var missing = await service.GetDetailsAsync(9999);

        await Assert.That(details).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(details!.Id).IsEqualTo(schedule.Id);
            await Assert.That(details.WorkingDate).IsEqualTo(new DateOnly(2026, 12, 4));
            await Assert.That(details.UserId).IsEqualTo(waiter.Id);
            await Assert.That(details.WaiterFullName).IsEqualTo("Іван Петренко");
            await Assert.That(details.Places.Select(p => p.Number).ToArray())
                .IsEquivalentTo([3, 10, 11], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetForEditAsync_ReturnsDtoWhenFoundAndNullWhenMissing()
    {
        var (waiter, _, _) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();
        var created = await service.CreateAsync(new ScheduleEditDto
        {
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 6)
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var found = await service.GetForEditAsync(created.Value);
        var missing = await service.GetForEditAsync(9999);

        await Assert.That(found).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(found!.Id).IsEqualTo(created.Value);
            await Assert.That(found.UserId).IsEqualTo(waiter.Id);
            await Assert.That(found.WorkingDate).IsEqualTo(new DateOnly(2026, 12, 6));
            await Assert.That(missing).IsNull();
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsNotFoundForMissingSchedule()
    {
        var (waiter, _, _) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();

        var result = await service.UpdateAsync(new ScheduleEditDto
        {
            Id = 9999,
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 7)
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task DeleteAsync_RemovesExistingScheduleAndReturnsNotFoundForMissing()
    {
        var (waiter, _, _) = await SeedWaiterAndPlacesAsync();
        var service = CreateService();
        var created = await service.CreateAsync(new ScheduleEditDto
        {
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 8)
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var missing = await service.DeleteAsync(9999);
        var deleted = await service.DeleteAsync(created.Value);
        var persisted = await db.Context.Schedules.AsNoTracking().FirstOrDefaultAsync(s => s.Id == created.Value);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(deleted.IsSuccess).IsTrue();
            await Assert.That(persisted).IsNull();
        }
    }

    [Test]
    public async Task GetSchedulePlacesForEditAsync_ReturnsNullWhenMissingAndExcludesArchivedPlaces()
    {
        var (waiter, place10, place11) = await SeedWaiterAndPlacesAsync();
        var archivedPlace = new Place { Number = 1, IsArchived = true };
        var schedule = new Schedule
        {
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 9),
            Places = [place11]
        };
        db.Context.AddRange(archivedPlace, schedule);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missing = await service.GetSchedulePlacesForEditAsync(9999);
        var editDto = await service.GetSchedulePlacesForEditAsync(schedule.Id);

        await Assert.That(editDto).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(editDto!.ScheduleId).IsEqualTo(schedule.Id);
            await Assert.That(editDto.WorkingDate).IsEqualTo(new DateOnly(2026, 12, 9));
            await Assert.That(editDto.WaiterFullName).IsEqualTo("Іван Петренко");
            await Assert.That(editDto.AllPlaces.Select(p => p.Number).ToArray())
                .IsEquivalentTo([10, 11], CollectionOrdering.Matching);
            await Assert.That(editDto.SelectedPlaceIds)
                .IsEquivalentTo([place11.Id], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task UpdateSchedulePlacesAsync_ReturnsNotFoundWhenMissingAndIgnoresArchivedOrUnknownPlaces()
    {
        var (waiter, place10, place11) = await SeedWaiterAndPlacesAsync();
        var archivedPlace = new Place { Number = 50, IsArchived = true };
        db.Context.Places.Add(archivedPlace);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var schedule = await service.CreateAsync(new ScheduleEditDto
        {
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 10)
        });
        await Assert.That(schedule.IsSuccess).IsTrue();
        await service.UpdateSchedulePlacesAsync(schedule.Value, [place10.Id]);

        var missingResult = await service.UpdateSchedulePlacesAsync(9999, [place10.Id]);
        var updateResult = await service.UpdateSchedulePlacesAsync(schedule.Value, [place11.Id, place11.Id, archivedPlace.Id, 9999]);
        var persisted = await db.Context.Schedules
            .AsNoTracking()
            .Include(s => s.Places)
            .SingleAsync(s => s.Id == schedule.Value);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(updateResult.IsSuccess).IsTrue();
            await Assert.That(persisted.Places.Select(p => p.Id).ToArray())
                .IsEquivalentTo([place11.Id], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetWaiterPlacesForDateAsync_ReturnsEmptyWhenNoScheduleAndExcludesArchivedPlaces()
    {
        var (waiter, place10, _) = await SeedWaiterAndPlacesAsync();
        var archivedPlace = new Place { Number = 2, IsArchived = true };
        var day = new DateOnly(2026, 12, 12);
        var schedule = new Schedule
        {
            UserId = waiter.Id,
            WorkingDate = day,
            Places = [place10, archivedPlace]
        };
        db.Context.AddRange(archivedPlace, schedule);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var noSchedule = await service.GetWaiterPlacesForDateAsync(waiter.Id, new DateOnly(2026, 12, 31));
        var activePlaces = await service.GetWaiterPlacesForDateAsync(waiter.Id, day);

        var onlyPlace = await Assert.That(activePlaces).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(noSchedule).IsEmpty();
            await Assert.That(onlyPlace.Id).IsEqualTo(place10.Id);
            await Assert.That(onlyPlace.Number).IsEqualTo(10);
        }
    }

    [Test]
    public async Task CreateAsync_RejectsNonWaiterOrMissingUserId()
    {
        var service = CreateService();

        var result = await service.CreateAsync(new ScheduleEditDto
        {
            UserId = "cook-or-missing",
            WorkingDate = new DateOnly(2026, 12, 15)
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task UpdateAsync_And_UpdateSchedulePlacesAsync_DetectStaleVersionConflict()
    {
        var (waiter, place1, place2) = await SeedWaiterAndPlacesAsync();
        var schedule = new Schedule
        {
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 20),
            Version = 5u,
            Places = [place1]
        };
        db.Context.Schedules.Add(schedule);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var staleUpdate = await service.UpdateAsync(new ScheduleEditDto
        {
            Id = schedule.Id,
            Version = 1u,
            UserId = waiter.Id,
            WorkingDate = new DateOnly(2026, 12, 21)
        });
        var stalePlaces = await service.UpdateSchedulePlacesAsync(schedule.Id, [place2.Id], version: 1u);

        using (Assert.Multiple())
        {
            await Assert.That(staleUpdate.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(stalePlaces.Status).IsEqualTo(ResultStatus.Conflict);
        }
    }

    private sealed class FakeWaiterChecker(IEnumerable<string> waiterIds) : IUserManagementService
    {
        private readonly HashSet<string> _waiters = new(waiterIds, StringComparer.Ordinal);

        public Task<bool> IsWaiterAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_waiters.Contains(userId));

        public Task<PagedResult<UserListItemDto>> GetUsersAsync(int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserEditDto?> GetUserForEditAsync(string id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<WaiterOptionDto>> GetWaitersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result<string>> CreateUserAsync(CreateUserDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> UpdateUserAsync(UserEditDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeleteUserAsync(string id, string? actorUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeactivateUserAsync(string id, string? actorUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> ActivateUserAsync(string id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> ResetPasswordAsync(AdminResetPasswordDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> UnlockUserAsync(string id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> CreateRoleAsync(string roleName, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> DeleteRoleAsync(string roleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserRolesEditDto?> GetUserRolesAsync(string userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Result> UpdateUserRolesAsync(string userId, IReadOnlyCollection<string> roles, string? actorUserId = null, CancellationToken cancellationToken = default, string? concurrencyStamp = null) => throw new NotImplementedException();
    }
}
