using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Domain.Constants;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Infrastructure.Identity;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Identity;

[ClassDataSource<IdentityTestFixture>(Shared = SharedType.None)]
public sealed class UserManagementServiceTests(IdentityTestFixture fixture)
{
    private async Task<string> CreateSeedUserAsync(
        string userName,
        string email,
        string name,
        string surname,
        string password = "Password1",
        params string[] roles)
    {
        var service = fixture.CreateService();
        var created = await service.CreateUserAsync(new CreateUserDto
        {
            UserName = userName,
            Email = email,
            Name = name,
            Surname = surname,
            Password = password
        });
        await Assert.That(created.IsSuccess).IsTrue();

        foreach (var role in roles)
        {
            if (!await fixture.RoleManager.RoleExistsAsync(role))
            {
                var roleCreate = await fixture.RoleManager.CreateAsync(new IdentityRole(role));
                await Assert.That(roleCreate.Succeeded).IsTrue();
            }
        }

        if (roles.Length > 0)
        {
            var assign = await service.UpdateUserRolesAsync(created.Value!, roles);
            await Assert.That(assign.IsSuccess).IsTrue();
        }

        return created.Value!;
    }

    [Test]
    public async Task GetUsersAsync_OrdersBySurnameThenNamePaginatesAndIncludesSortedRoles()
    {
        var userA = await CreateSeedUserAsync("u1", "u1@test.local", "Борис", "Шевченко", roles: [AppRoles.Waiter, AppRoles.AdminIS]);
        var userB = await CreateSeedUserAsync("u2", "u2@test.local", "Андрій", "Коваленко");
        var userC = await CreateSeedUserAsync("u3", "u3@test.local", "Василь", "Коваленко", roles: [AppRoles.Cooker]);

        var service = fixture.CreateService();

        var page1 = await service.GetUsersAsync(1, 2);
        var page2 = await service.GetUsersAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(u => u.Id).ToArray())
                .IsEquivalentTo([userB, userC], CollectionOrdering.Matching);
            await Assert.That(page1.Items[0].Roles).IsEmpty();
            await Assert.That(page1.Items[1].Roles.ToArray())
                .IsEquivalentTo([AppRoles.Cooker], CollectionOrdering.Matching);

            await Assert.That(page2.Items.Select(u => u.Id).ToArray())
                .IsEquivalentTo([userA], CollectionOrdering.Matching);
            await Assert.That(page2.Items[0].UserName).IsEqualTo("u1");
            await Assert.That(page2.Items[0].Email).IsEqualTo("u1@test.local");
            await Assert.That(page2.Items[0].Roles.ToArray())
                .IsEquivalentTo([AppRoles.AdminIS, AppRoles.Waiter], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetUserForEditAsync_ReturnsDistinctUserNameAndEmailAndNullWhenMissing()
    {
        var userId = await CreateSeedUserAsync("login_only", "contact@restaurant.local", "Олена", "Бондар");
        var service = fixture.CreateService();

        var editDto = await service.GetUserForEditAsync(userId);
        var missing = await service.GetUserForEditAsync("missing-user-id");

        await Assert.That(editDto).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(editDto!.Id).IsEqualTo(userId);
            await Assert.That(editDto.UserName).IsEqualTo("login_only");
            await Assert.That(editDto.Email).IsEqualTo("contact@restaurant.local");
            await Assert.That(editDto.Name).IsEqualTo("Олена");
            await Assert.That(editDto.Surname).IsEqualTo("Бондар");
        }
    }

    [Test]
    public async Task GetWaitersAsync_ReturnsOnlyWaitersSortedBySurnameThenName()
    {
        var waiterZ = await CreateSeedUserAsync("w_z", "wz@test.local", "Олег", "Яковенко", roles: [AppRoles.Waiter]);
        var waiterA = await CreateSeedUserAsync("w_a", "wa@test.local", "Анна", "Бойко", roles: [AppRoles.Waiter]);
        await CreateSeedUserAsync("cook", "cook@test.local", "Петро", "Абрамов", roles: [AppRoles.Cooker]);

        var service = fixture.CreateService();

        var waiters = await service.GetWaitersAsync();

        using (Assert.Multiple())
        {
            await Assert.That(waiters.Select(w => w.Id).ToArray())
                .IsEquivalentTo([waiterA, waiterZ], CollectionOrdering.Matching);
            await Assert.That(waiters.Select(w => w.FullName).ToArray())
                .IsEquivalentTo(["Анна Бойко", "Олег Яковенко"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task CreateUserAsync_TrimsFieldsPreservesDistinctUserNameAndEmailAndHashesPassword()
    {
        var service = fixture.CreateService();

        var created = await service.CreateUserAsync(new CreateUserDto
        {
            UserName = "  staff_login  ",
            Email = "  staff.email@restaurant.local  ",
            Name = "  Тарас  ",
            Surname = "  Мельник  ",
            Password = "StrongPass1"
        });

        await Assert.That(created.IsSuccess).IsTrue();
        var persisted = await fixture.UserManager.FindByIdAsync(created.Value!);
        await Assert.That(persisted).IsNotNull();
        var passwordValid = await fixture.UserManager.CheckPasswordAsync(persisted!, "StrongPass1");

        using (Assert.Multiple())
        {
            await Assert.That(persisted!.UserName).IsEqualTo("staff_login");
            await Assert.That(persisted.Email).IsEqualTo("staff.email@restaurant.local");
            await Assert.That(persisted.Name).IsEqualTo("Тарас");
            await Assert.That(persisted.Surname).IsEqualTo("Мельник");
            await Assert.That(passwordValid).IsTrue();
        }
    }

    [Test]
    public async Task CreateUserAsync_RejectsWeakPasswordDuplicateUserNameAndDuplicateEmail()
    {
        await CreateSeedUserAsync("existing_user", "existing@test.local", "Іван", "Іванов");
        var service = fixture.CreateService();

        var weakPassword = await service.CreateUserAsync(new CreateUserDto
        {
            UserName = "weak_user",
            Email = "weak@test.local",
            Name = "А",
            Surname = "Б",
            Password = "short"
        });
        var dupUserName = await service.CreateUserAsync(new CreateUserDto
        {
            UserName = "existing_user",
            Email = "different@test.local",
            Name = "А",
            Surname = "Б",
            Password = "ValidPass1"
        });
        var dupEmail = await service.CreateUserAsync(new CreateUserDto
        {
            UserName = "unique_login",
            Email = "existing@test.local",
            Name = "А",
            Surname = "Б",
            Password = "ValidPass1"
        });

        using (Assert.Multiple())
        {
            await Assert.That(weakPassword.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(weakPassword.Errors).IsNotEmpty();
            await Assert.That(dupUserName.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(dupEmail.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task UpdateUserAsync_ReturnsNotFoundWhenUserMissing()
    {
        var service = fixture.CreateService();

        var result = await service.UpdateUserAsync(new UserEditDto
        {
            Id = "missing-id",
            UserName = "login",
            Email = "login@test.local",
            Name = "А",
            Surname = "Б"
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task UpdateUserAsync_UpdatesAndTrimsDistinctUserNameEmailAndNames()
    {
        var userId = await CreateSeedUserAsync("old_login", "old@test.local", "Старе", "Прізвище");
        var service = fixture.CreateService();

        var result = await service.UpdateUserAsync(new UserEditDto
        {
            Id = userId,
            UserName = "  new_login  ",
            Email = "  new.email@test.local  ",
            Name = "  Нове  ",
            Surname = "  Ім'я  "
        });

        var updated = await fixture.UserManager.FindByIdAsync(userId);
        await Assert.That(updated).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(updated!.UserName).IsEqualTo("new_login");
            await Assert.That(updated.Email).IsEqualTo("new.email@test.local");
            await Assert.That(updated.Name).IsEqualTo("Нове");
            await Assert.That(updated.Surname).IsEqualTo("Ім'я");
        }
    }

    [Test]
    public async Task UpdateUserAsync_RejectsCollidingEmailWithAnotherUser()
    {
        var user1 = await CreateSeedUserAsync("user_one", "one@test.local", "А", "Б");
        await CreateSeedUserAsync("user_two", "two@test.local", "В", "Г");
        var service = fixture.CreateService();

        var result = await service.UpdateUserAsync(new UserEditDto
        {
            Id = user1,
            UserName = "user_one",
            Email = "two@test.local",
            Name = "А",
            Surname = "Б"
        });

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).IsNotEmpty();
        }
    }

    [Test]
    public async Task DeleteUserAsync_ReturnsNotFoundWhenUserMissing()
    {
        var service = fixture.CreateService();

        var result = await service.DeleteUserAsync("missing-id");

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task DeleteUserAsync_BlocksDeletionWhenUserHasLinkedOrder()
    {
        var userId = await CreateSeedUserAsync("waiter_order", "wo@test.local", "Олег", "Замовлення");
        var place = new Place { Number = 1 };
        fixture.Context.Places.Add(place);
        await fixture.Context.SaveChangesAsync();

        fixture.Context.Orders.Add(new Order
        {
            CreateTime = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
            PlaceId = place.Id,
            UserId = userId,
            Status = CustomerOrderStatus.Open
        });
        await fixture.Context.SaveChangesAsync();

        var service = fixture.CreateService();

        var result = await service.DeleteUserAsync(userId);
        var stillExists = await fixture.UserManager.FindByIdAsync(userId);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stillExists).IsNotNull();
        }
    }

    [Test]
    public async Task DeleteUserAsync_BlocksDeletionWhenUserHasLinkedIngredientOrder()
    {
        var userId = await CreateSeedUserAsync("cook_ing", "ci@test.local", "Ігор", "Закупка");
        fixture.Context.OrderIngredients.Add(new OrderIngredients
        {
            CreateDate = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
            OrderDate = new DateOnly(2026, 12, 1),
            Status = IngredientOrderStatus.Open,
            UserId = userId
        });
        await fixture.Context.SaveChangesAsync();

        var service = fixture.CreateService();

        var result = await service.DeleteUserAsync(userId);
        var stillExists = await fixture.UserManager.FindByIdAsync(userId);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stillExists).IsNotNull();
        }
    }

    [Test]
    public async Task DeleteUserAsync_BlocksDeletionWhenUserHasLinkedSchedule()
    {
        var userId = await CreateSeedUserAsync("waiter_sched", "ws@test.local", "Марія", "Графік");
        fixture.Context.Schedules.Add(new Schedule
        {
            UserId = userId,
            WorkingDate = new DateOnly(2026, 12, 1)
        });
        await fixture.Context.SaveChangesAsync();

        var service = fixture.CreateService();

        var result = await service.DeleteUserAsync(userId);
        var stillExists = await fixture.UserManager.FindByIdAsync(userId);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stillExists).IsNotNull();
        }
    }

    [Test]
    public async Task DeleteUserAsync_DeletesUnreferencedUser()
    {
        var userId = await CreateSeedUserAsync("removable", "rem@test.local", "Тест", "Користувач");
        var service = fixture.CreateService();

        var result = await service.DeleteUserAsync(userId);
        var deleted = await fixture.UserManager.FindByIdAsync(userId);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(deleted).IsNull();
        }
    }

    [Test]
    public async Task DeleteUserAsync_ReturnsValidationErrorWhenUserManagerDeleteFails()
    {
        var userId = await CreateSeedUserAsync("fail_del", "faildel@test.local", "Тест", "Помилка");
        using var failingManager = CreateFailingUserManager(failDelete: true);
        var service = fixture.CreateService(userManagerOverride: failingManager);

        var result = await service.DeleteUserAsync(userId);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Contains("Simulated delete failure.");
        }
    }

    [Test]
    public async Task ResetPasswordAsync_ReturnsNotFoundWhenUserMissing()
    {
        var service = fixture.CreateService();

        var result = await service.ResetPasswordAsync(new AdminResetPasswordDto
        {
            Id = "missing-id",
            UserName = "ghost",
            NewPassword = "NewPassword1",
            ConfirmPassword = "NewPassword1"
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task ResetPasswordAsync_ResetsPasswordViaTokenAndInvalidatesOldPassword()
    {
        var userId = await CreateSeedUserAsync("reset_user", "reset@test.local", "Олексій", "Скидання", password: "OldPassword1");
        var service = fixture.CreateService();

        var result = await service.ResetPasswordAsync(new AdminResetPasswordDto
        {
            Id = userId,
            UserName = "reset_user",
            NewPassword = "NewPassword2",
            ConfirmPassword = "NewPassword2"
        });

        var user = await fixture.UserManager.FindByIdAsync(userId);
        await Assert.That(user).IsNotNull();
        var oldWorks = await fixture.UserManager.CheckPasswordAsync(user!, "OldPassword1");
        var newWorks = await fixture.UserManager.CheckPasswordAsync(user!, "NewPassword2");

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(oldWorks).IsFalse();
            await Assert.That(newWorks).IsTrue();
        }
    }

    [Test]
    public async Task ResetPasswordAsync_RejectsWeakPasswordAndPreservesOldPassword()
    {
        var userId = await CreateSeedUserAsync("reset_weak", "resetweak@test.local", "Олексій", "Слабкий", password: "OldPassword1");
        var service = fixture.CreateService();

        var result = await service.ResetPasswordAsync(new AdminResetPasswordDto
        {
            Id = userId,
            UserName = "reset_weak",
            NewPassword = "weak",
            ConfirmPassword = "weak"
        });

        var user = await fixture.UserManager.FindByIdAsync(userId);
        await Assert.That(user).IsNotNull();
        var oldStillWorks = await fixture.UserManager.CheckPasswordAsync(user!, "OldPassword1");

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).IsNotEmpty();
            await Assert.That(oldStillWorks).IsTrue();
        }
    }

    [Test]
    public async Task CreateAndGetRolesAsync_TrimsValidatesBlankRejectsDuplicateAndOrdersAlphabetically()
    {
        var service = fixture.CreateService();

        var blank = await service.CreateRoleAsync("   ");
        var createZ = await service.CreateRoleAsync("  supervisor  ");
        var createA = await service.CreateRoleAsync("barista");
        var duplicate = await service.CreateRoleAsync("barista");
        var roles = await service.GetRolesAsync();

        using (Assert.Multiple())
        {
            await Assert.That(blank.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(createZ.IsSuccess).IsTrue();
            await Assert.That(createA.IsSuccess).IsTrue();
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(roles.Select(r => r.Name).ToArray())
                .IsEquivalentTo(["barista", "supervisor"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task DeleteRoleAsync_ReturnsNotFoundForMissingRole()
    {
        var service = fixture.CreateService();

        var result = await service.DeleteRoleAsync("missing-role-id");

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    [Arguments(AppRoles.AdminIS)]
    [Arguments(AppRoles.AdminRes)]
    [Arguments(AppRoles.Waiter)]
    [Arguments(AppRoles.Cooker)]
    [Arguments("ADMINIS")]
    public async Task DeleteRoleAsync_ProtectsSystemRolesCaseInsensitively(string systemRoleName)
    {
        var createRole = await fixture.RoleManager.CreateAsync(new IdentityRole(systemRoleName));
        await Assert.That(createRole.Succeeded).IsTrue();
        var role = await fixture.RoleManager.FindByNameAsync(systemRoleName);
        await Assert.That(role).IsNotNull();

        var service = fixture.CreateService();

        var result = await service.DeleteRoleAsync(role!.Id);
        var stillExists = await fixture.RoleManager.FindByIdAsync(role.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stillExists).IsNotNull();
        }
    }

    [Test]
    public async Task DeleteRoleAsync_DeletesCustomRole()
    {
        var service = fixture.CreateService();
        await service.CreateRoleAsync("manager");
        var role = await fixture.RoleManager.FindByNameAsync("manager");
        await Assert.That(role).IsNotNull();

        var result = await service.DeleteRoleAsync(role!.Id);
        var deleted = await fixture.RoleManager.FindByIdAsync(role.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(deleted).IsNull();
        }
    }

    [Test]
    public async Task DeleteRoleAsync_ReturnsValidationErrorWhenRoleManagerDeleteFails()
    {
        var service = fixture.CreateService();
        await service.CreateRoleAsync("custom_fail");
        var role = await fixture.RoleManager.FindByNameAsync("custom_fail");
        await Assert.That(role).IsNotNull();

        using var failingRoleManager = CreateFailingRoleManager();
        var failingService = fixture.CreateService(roleManagerOverride: failingRoleManager);

        var result = await failingService.DeleteRoleAsync(role!.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Contains("Simulated role delete failure.");
        }
    }

    [Test]
    public async Task GetUserRolesAsync_ReturnsSortedAllRolesAndSelectedRolesOrNullWhenMissing()
    {
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Waiter));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Cooker));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.AdminIS));
        var userId = await CreateSeedUserAsync("role_reader", "rr@test.local", "Наталія", "Ролі", roles: [AppRoles.Waiter]);

        var service = fixture.CreateService();

        var dto = await service.GetUserRolesAsync(userId);
        var missing = await service.GetUserRolesAsync("missing-id");

        await Assert.That(dto).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(dto!.UserId).IsEqualTo(userId);
            await Assert.That(dto.UserName).IsEqualTo("role_reader");
            await Assert.That(dto.UserEmail).IsEqualTo("rr@test.local");
            await Assert.That(dto.AllRoles.ToArray())
                .IsEquivalentTo([AppRoles.AdminIS, AppRoles.Cooker, AppRoles.Waiter], CollectionOrdering.Matching);
            await Assert.That(dto.SelectedRoles.ToArray())
                .IsEquivalentTo([AppRoles.Waiter], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task UpdateUserRolesAsync_ReturnsNotFoundWhenUserMissing()
    {
        var service = fixture.CreateService();

        var result = await service.UpdateUserRolesAsync("missing-id", [AppRoles.Waiter]);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.NotFound);
    }

    [Test]
    public async Task UpdateUserRolesAsync_AddsRemovesDeduplicatesFiltersBlankAndSupportsNoOp()
    {
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Waiter));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Cooker));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.AdminRes));
        var userId = await CreateSeedUserAsync("role_changer", "rc@test.local", "Дмитро", "Зміна", roles: [AppRoles.Waiter]);
        var service = fixture.CreateService();

        // Add Cooker, remove Waiter, ignore duplicates and whitespace
        var update = await service.UpdateUserRolesAsync(userId, [AppRoles.Cooker, AppRoles.Cooker, "   ", AppRoles.AdminRes]);
        var noOp = await service.UpdateUserRolesAsync(userId, [AppRoles.AdminRes, AppRoles.Cooker]);

        var user = await fixture.UserManager.FindByIdAsync(userId);
        await Assert.That(user).IsNotNull();
        var currentRoles = (await fixture.UserManager.GetRolesAsync(user!)).OrderBy(r => r).ToArray();

        using (Assert.Multiple())
        {
            await Assert.That(update.IsSuccess).IsTrue();
            await Assert.That(noOp.IsSuccess).IsTrue();
            await Assert.That(currentRoles)
                .IsEquivalentTo([AppRoles.AdminRes, AppRoles.Cooker], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task UpdateUserRolesAsync_ReturnsValidationErrorWhenAddToRolesFails()
    {
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Waiter));
        var userId = await CreateSeedUserAsync("add_fail", "addfail@test.local", "А", "Б");
        using var failingManager = CreateFailingUserManager(failAddToRoles: true);
        var service = fixture.CreateService(userManagerOverride: failingManager);

        var result = await service.UpdateUserRolesAsync(userId, [AppRoles.Waiter]);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Contains("Simulated add roles failure.");
        }
    }

    [Test]
    public async Task UpdateUserRolesAsync_ReturnsValidationErrorWhenRemoveFromRolesFails()
    {
        var userId = await CreateSeedUserAsync("rem_fail", "remfail@test.local", "А", "Б", roles: [AppRoles.Waiter]);
        using var failingManager = CreateFailingUserManager(failRemoveFromRoles: true);
        var service = fixture.CreateService(userManagerOverride: failingManager);

        var result = await service.UpdateUserRolesAsync(userId, []);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Contains("Simulated remove roles failure.");
        }
    }

    [Test]
    public async Task DeleteUserAsync_RejectsSelfDeletionAndLastAdminISDeletion()
    {
        var adminId = await CreateSeedUserAsync("only_admin", "onlyadmin@test.local", "Адмін", "Головний", roles: [AppRoles.AdminIS]);
        var service = fixture.CreateService();

        var selfDelete = await service.DeleteUserAsync(adminId, actorUserId: adminId);
        var lastAdminDelete = await service.DeleteUserAsync(adminId, actorUserId: "other-actor");
        var stripLastAdminRole = await service.UpdateUserRolesAsync(adminId, [], actorUserId: adminId);

        using (Assert.Multiple())
        {
            await Assert.That(selfDelete.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(lastAdminDelete.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(stripLastAdminRole.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task UnlockUserAsync_ClearsLockoutAndIsWaiterAsync_DetectsRole()
    {
        var waiterId = await CreateSeedUserAsync("locked_waiter", "lw@test.local", "Олег", "Заблокований", roles: [AppRoles.Waiter]);
        var user = await fixture.UserManager.FindByIdAsync(waiterId);
        await fixture.UserManager.SetLockoutEndDateAsync(user!, fixture.TimeProvider.GetUtcNow().AddMinutes(10));

        var service = fixture.CreateService();
        var isWaiter = await service.IsWaiterAsync(waiterId);
        var notWaiter = await service.IsWaiterAsync("missing-user");
        var unlockResult = await service.UnlockUserAsync(waiterId);
        var reloaded = await fixture.UserManager.FindByIdAsync(waiterId);

        using (Assert.Multiple())
        {
            await Assert.That(isWaiter).IsTrue();
            await Assert.That(notWaiter).IsFalse();
            await Assert.That(unlockResult.IsSuccess).IsTrue();
            await Assert.That(reloaded!.LockoutEnd).IsNull();
        }
    }

    [Test]
    public async Task UpdateAsync_RejectsStaleConcurrencyStamp()
    {
        var userId = await CreateSeedUserAsync("stamp_user", "stamp@test.local", "Петро", "Степовий");
        var service = fixture.CreateService();

        var conflict = await service.UpdateUserAsync(new UserEditDto
        {
            Id = userId,
            ConcurrencyStamp = "stale-stamp-value",
            UserName = "stamp_user",
            Email = "stamp@test.local",
            Name = "Петро",
            Surname = "Новий"
        });

        await Assert.That(conflict.Status).IsEqualTo(ResultStatus.Conflict);
    }

    [Test]
    public async Task UpdateUserRolesAsync_RejectsUnknownRoleAndRollsBackOnIdentityFailure()
    {
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Waiter));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Cooker));
        var userId = await CreateSeedUserAsync("role_user", "role@test.local", "Ірина", "Коваль", roles: [AppRoles.Waiter]);

        var service = fixture.CreateService();
        var unknownResult = await service.UpdateUserRolesAsync(userId, ["non_existent_role"], "actor-1");

        var failingAddService = fixture.CreateService(userManagerOverride: CreateFailingUserManager(failAddToRoles: true));
        var failAddResult = await failingAddService.UpdateUserRolesAsync(userId, [AppRoles.Cooker], "actor-1");
        var rolesAfterRollback = await fixture.UserManager.GetRolesAsync((await fixture.UserManager.FindByIdAsync(userId))!);

        using (Assert.Multiple())
        {
            await Assert.That(unknownResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(failAddResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(rolesAfterRollback).Contains(AppRoles.Waiter);
            await Assert.That(rolesAfterRollback).DoesNotContain(AppRoles.Cooker);
        }
    }

    [Test]
    public async Task CreateUserAsync_FailureLogsContainOnlyErrorCodesAndNoPii()
    {
        var capturingLogger = new MessageCapturingLogger<UserManagementService>();
        var service = fixture.CreateService(loggerOverride: capturingLogger);

        await service.CreateUserAsync(new CreateUserDto
        {
            UserName = "secret_pii_login",
            Email = "secret_pii@restaurant.local",
            Name = "Таємний",
            Surname = "Користувач",
            Password = "123" // fails password policy
        });

        await Assert.That(capturingLogger.Messages).IsNotEmpty();
        using (Assert.Multiple())
        {
            await Assert.That(capturingLogger.Messages.Any(m => m.Contains("PasswordTooShort", StringComparison.Ordinal))).IsTrue();
            await Assert.That(capturingLogger.Messages.Any(m =>
                m.Contains("secret_pii_login", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("secret_pii@restaurant.local", StringComparison.OrdinalIgnoreCase))).IsFalse();
        }
    }

    private FailingUserManager CreateFailingUserManager(
        bool failDelete = false,
        bool failAddToRoles = false,
        bool failRemoveFromRoles = false) =>
        new(
            fixture.ScopeServices.GetRequiredService<IUserStore<User>>(),
            fixture.ScopeServices.GetRequiredService<IOptions<IdentityOptions>>(),
            fixture.ScopeServices.GetRequiredService<IPasswordHasher<User>>(),
            fixture.ScopeServices.GetServices<IUserValidator<User>>(),
            fixture.ScopeServices.GetServices<IPasswordValidator<User>>(),
            fixture.ScopeServices.GetRequiredService<ILookupNormalizer>(),
            fixture.ScopeServices.GetRequiredService<IdentityErrorDescriber>(),
            fixture.ScopeServices,
            NullLogger<UserManager<User>>.Instance,
            failDelete,
            failAddToRoles,
            failRemoveFromRoles);

    private FailingRoleManager CreateFailingRoleManager() =>
        new(
            fixture.ScopeServices.GetRequiredService<IRoleStore<IdentityRole>>(),
            fixture.ScopeServices.GetServices<IRoleValidator<IdentityRole>>(),
            fixture.ScopeServices.GetRequiredService<ILookupNormalizer>(),
            fixture.ScopeServices.GetRequiredService<IdentityErrorDescriber>(),
            NullLogger<RoleManager<IdentityRole>>.Instance);

    private sealed class MessageCapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private sealed class FailingUserManager(
        IUserStore<User> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<User> passwordHasher,
        IEnumerable<IUserValidator<User>> userValidators,
        IEnumerable<IPasswordValidator<User>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        Microsoft.Extensions.Logging.ILogger<UserManager<User>> logger,
        bool failDelete,
        bool failAddToRoles,
        bool failRemoveFromRoles)
        : UserManager<User>(store, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, logger)
    {
        public override Task<IdentityResult> DeleteAsync(User user) =>
            failDelete
                ? Task.FromResult(IdentityResult.Failed(new IdentityError { Description = "Simulated delete failure." }))
                : base.DeleteAsync(user);

        public override Task<IdentityResult> AddToRolesAsync(User user, IEnumerable<string> roles) =>
            failAddToRoles
                ? Task.FromResult(IdentityResult.Failed(new IdentityError { Description = "Simulated add roles failure." }))
                : base.AddToRolesAsync(user, roles);

        public override Task<IdentityResult> RemoveFromRolesAsync(User user, IEnumerable<string> roles) =>
            failRemoveFromRoles
                ? Task.FromResult(IdentityResult.Failed(new IdentityError { Description = "Simulated remove roles failure." }))
                : base.RemoveFromRolesAsync(user, roles);
    }

    private sealed class FailingRoleManager(
        IRoleStore<IdentityRole> store,
        IEnumerable<IRoleValidator<IdentityRole>> roleValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        Microsoft.Extensions.Logging.ILogger<RoleManager<IdentityRole>> logger)
        : RoleManager<IdentityRole>(store, roleValidators, keyNormalizer, errors, logger)
    {
        public override Task<IdentityResult> DeleteAsync(IdentityRole role) =>
            Task.FromResult(IdentityResult.Failed(new IdentityError { Description = "Simulated role delete failure." }));
    }

    [Test]
    public async Task DeactivateAndActivateUserAsync_EnforceGuards_CleanSchedules_AndRotateSecurityStamp()
    {
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.AdminIS));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Waiter));

        var adminId = await CreateSeedUserAsync("only_admin", "only_admin@test.local", "Адмін", "Один");
        var waiterId = await CreateSeedUserAsync("waiter_deact", "waiter_deact@test.local", "Офіціант", "Два");
        await fixture.UserManager.AddToRoleAsync((await fixture.UserManager.FindByIdAsync(adminId))!, AppRoles.AdminIS);
        var waiter = (await fixture.UserManager.FindByIdAsync(waiterId))!;
        await fixture.UserManager.AddToRoleAsync(waiter, AppRoles.Waiter);
        var initialStamp = waiter.SecurityStamp;

        var pastDate = fixture.Clock.Today.AddDays(-1);
        var todayDate = fixture.Clock.Today;
        var futureDate = fixture.Clock.Today.AddDays(2);
        fixture.Context.Schedules.AddRange(
            new Schedule { UserId = waiterId, WorkingDate = pastDate },
            new Schedule { UserId = waiterId, WorkingDate = todayDate },
            new Schedule { UserId = waiterId, WorkingDate = futureDate });
        await fixture.Context.SaveChangesAsync();

        var service = fixture.CreateService();
        var selfDeactivate = await service.DeactivateUserAsync(adminId, adminId);
        var lastAdminDeactivate = await service.DeactivateUserAsync(adminId, "other-admin");
        var deactivateOk = await service.DeactivateUserAsync(waiterId, adminId);

        var reloadedWaiter = await fixture.UserManager.FindByIdAsync(waiterId);
        var deactivatedIsActive = reloadedWaiter!.IsActive;
        var deactivatedLockoutEnd = reloadedWaiter.LockoutEnd;
        var deactivatedStamp = reloadedWaiter.SecurityStamp;
        var remainingSchedules = await fixture.Context.Schedules.AsNoTracking()
            .Where(s => s.UserId == waiterId)
            .Select(s => s.WorkingDate)
            .ToListAsync();
        var isWaiterAfterDeactivate = await service.IsWaiterAsync(waiterId);

        var activateOk = await service.ActivateUserAsync(waiterId);
        var reactivatedWaiter = await fixture.UserManager.FindByIdAsync(waiterId);

        using (Assert.Multiple())
        {
            await Assert.That(selfDeactivate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(lastAdminDeactivate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(deactivateOk.IsSuccess).IsTrue();
            await Assert.That(deactivatedIsActive).IsFalse();
            await Assert.That(deactivatedLockoutEnd).IsEqualTo(DateTimeOffset.MaxValue);
            await Assert.That(deactivatedStamp).IsNotEqualTo(initialStamp);
            await Assert.That(remainingSchedules).IsEquivalentTo([pastDate]);
            await Assert.That(isWaiterAfterDeactivate).IsFalse();
            await Assert.That(activateOk.IsSuccess).IsTrue();
            await Assert.That(reactivatedWaiter!.IsActive).IsTrue();
            await Assert.That(reactivatedWaiter.LockoutEnd).IsNull();
        }
    }

    [Test]
    public async Task UpdateUserRolesAsync_DetectsStaleConcurrencyStamp_AndRemovesFutureWaiterSchedules()
    {
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Waiter));
        await fixture.RoleManager.CreateAsync(new IdentityRole(AppRoles.Cooker));

        var userId = await CreateSeedUserAsync("role_waiter", "rw@test.local", "Іван", "Ролі");
        var user = (await fixture.UserManager.FindByIdAsync(userId))!;
        await fixture.UserManager.AddToRoleAsync(user, AppRoles.Waiter);
        var currentStamp = user.ConcurrencyStamp;

        var todayDate = fixture.Clock.Today;
        var tomorrowDate = fixture.Clock.Today.AddDays(1);
        fixture.Context.Schedules.AddRange(
            new Schedule { UserId = userId, WorkingDate = todayDate },
            new Schedule { UserId = userId, WorkingDate = tomorrowDate });
        await fixture.Context.SaveChangesAsync();

        var service = fixture.CreateService();
        var stale = await service.UpdateUserRolesAsync(userId, [AppRoles.Cooker], concurrencyStamp: "stale-stamp");
        var updated = await service.UpdateUserRolesAsync(userId, [AppRoles.Cooker], concurrencyStamp: currentStamp);
        var remainingSchedules = await fixture.Context.Schedules.AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => s.WorkingDate)
            .ToListAsync();

        using (Assert.Multiple())
        {
            await Assert.That(stale.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(updated.IsSuccess).IsTrue();
            await Assert.That(remainingSchedules).IsEquivalentTo([todayDate]);
        }
    }
}
