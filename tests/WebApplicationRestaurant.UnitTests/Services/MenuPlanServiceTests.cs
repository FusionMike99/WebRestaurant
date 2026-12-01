using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.MenuPlanning;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class MenuPlanServiceTests(SqliteTestDb db)
{
    private MenuPlanService CreateService() =>
        new(db.Context, NullLogger<MenuPlanService>.Instance);

    [Test]
    public async Task CreateAsync_RejectsInvalidDateRange()
    {
        var service = CreateService();

        var result = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 10),
            PlanEndDate = new DateOnly(2026, 12, 5)
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreateAsync_RejectsOverlappingPlan()
    {
        var service = CreateService();
        var plan1 = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        });

        var overlapping = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 7),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });

        using (Assert.Multiple())
        {
            await Assert.That(plan1.IsSuccess).IsTrue();
            await Assert.That(overlapping.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task UpdateAsync_RejectsOverlappingWithAnotherPlan()
    {
        var service = CreateService();
        var plan1 = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        });
        var plan2 = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 8),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });
        await Assert.That(plan1.IsSuccess).IsTrue();
        await Assert.That(plan2.IsSuccess).IsTrue();

        // Editing plan2 to overlap plan1 must fail (regression for missing overlap check on Edit)
        var overlappingEdit = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = plan2.Value,
            PlanStartDate = new DateOnly(2026, 12, 6),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });

        await Assert.That(overlappingEdit.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task UpdateAsync_AllowsEditingSelfWithoutOverlapConflict()
    {
        var service = CreateService();
        var plan = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 8),
            PlanEndDate = new DateOnly(2026, 12, 14)
        });
        await Assert.That(plan.IsSuccess).IsTrue();

        // Editing plan within non-overlapping dates (including same start date) must succeed
        var selfEdit = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = plan.Value,
            PlanStartDate = new DateOnly(2026, 12, 8),
            PlanEndDate = new DateOnly(2026, 12, 15)
        });

        await Assert.That(selfEdit.IsSuccess).IsTrue();
    }

    [Test]
    public async Task GetActiveMenuDishesAsync_ReturnsAssignedDishesOnlyForCoveredDates()
    {
        var category = new Category { Name = "Салати" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Цезар", Weight = 250m, Cost = 180m, CategoryId = category.Id, DishUnitId = unit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var plan = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10)
        });
        var assign = await service.UpdateMenuDishesAsync(plan.Value, [dish.Id]);

        var active = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 5));
        var inactive = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 15));

        var activeDish = await Assert.That(active).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(assign.IsSuccess).IsTrue();
            await Assert.That(activeDish.Id).IsEqualTo(dish.Id);
            await Assert.That(inactive).IsEmpty();
        }
    }
}
