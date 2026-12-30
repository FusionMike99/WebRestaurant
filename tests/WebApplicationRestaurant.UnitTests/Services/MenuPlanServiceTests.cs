using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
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

    private async Task<(Category Category, DishUnit Unit)> SeedCatalogLookupsAsync()
    {
        var category = new Category { Name = "Салати" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();
        return (category, unit);
    }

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
        var persisted = await db.Context.MenuPlans.AsNoTracking().SingleAsync(p => p.Id == plan2.Value);

        using (Assert.Multiple())
        {
            await Assert.That(overlappingEdit.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 8));
            await Assert.That(persisted.PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 14));
        }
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
        var persisted = await db.Context.MenuPlans.AsNoTracking().SingleAsync(p => p.Id == plan.Value);

        using (Assert.Multiple())
        {
            await Assert.That(selfEdit.IsSuccess).IsTrue();
            await Assert.That(persisted.PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 8));
            await Assert.That(persisted.PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 15));
        }
    }

    [Test]
    public async Task GetActiveMenuDishesAsync_ReturnsAssignedDishesOnlyForCoveredDates()
    {
        var (category, unit) = await SeedCatalogLookupsAsync();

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

    [Test]
    public async Task GetPageAsync_OrdersByStartDateDescendingPaginatesAndCountsOnlyActiveDishes()
    {
        var (category, unit) = await SeedCatalogLookupsAsync();
        var activeDish = new Dish { Name = "Грецький", Weight = 250m, Cost = 150m, CategoryId = category.Id, DishUnitId = unit.Id };
        var archivedDish = new Dish { Name = "Архівний", Weight = 200m, Cost = 100m, CategoryId = category.Id, DishUnitId = unit.Id, IsArchived = true };
        db.Context.Dishes.AddRange(activeDish, archivedDish);
        await db.Context.SaveChangesAsync();

        var planOld = new MenuPlan { PlanStartDate = new DateOnly(2026, 11, 1), PlanEndDate = new DateOnly(2026, 11, 10) };
        var planMid = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10),
            Dishes = [activeDish, archivedDish]
        };
        var planNew = new MenuPlan { PlanStartDate = new DateOnly(2027, 1, 1), PlanEndDate = new DateOnly(2027, 1, 10) };
        db.Context.MenuPlans.AddRange(planOld, planMid, planNew);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page1 = await service.GetPageAsync(1, 2);
        var page2 = await service.GetPageAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(p => p.Id).ToArray())
                .IsEquivalentTo([planNew.Id, planMid.Id], CollectionOrdering.Matching);
            await Assert.That(page1.Items[1].PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 1));
            await Assert.That(page1.Items[1].PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 10));
            await Assert.That(page1.Items[1].DishesCount).IsEqualTo(1);
            await Assert.That(page2.Items.Select(p => p.Id).ToArray())
                .IsEquivalentTo([planOld.Id], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetDetailsAsync_ExcludesArchivedDishesOrdersByNameAndReturnsNullWhenMissing()
    {
        var (category, unit) = await SeedCatalogLookupsAsync();
        var dishB = new Dish { Name = "Цезар", Weight = 250m, Cost = 180m, CategoryId = category.Id, DishUnitId = unit.Id };
        var dishA = new Dish { Name = "Вінегрет", Weight = 200m, Cost = 120m, CategoryId = category.Id, DishUnitId = unit.Id };
        var archivedDish = new Dish { Name = "Архівний салат", Weight = 180m, Cost = 90m, CategoryId = category.Id, DishUnitId = unit.Id, IsArchived = true };
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 15),
            Dishes = [dishB, dishA, archivedDish]
        };
        db.Context.AddRange(dishB, dishA, archivedDish, plan);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var details = await service.GetDetailsAsync(plan.Id);
        var missing = await service.GetDetailsAsync(9999);

        await Assert.That(details).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(details!.Id).IsEqualTo(plan.Id);
            await Assert.That(details.PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 1));
            await Assert.That(details.PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 15));
            await Assert.That(details.Dishes.Select(d => d.Name).ToArray())
                .IsEquivalentTo(["Вінегрет", "Цезар"], CollectionOrdering.Matching);
            await Assert.That(details.Dishes[0].CategoryName).IsEqualTo("Салати");
            await Assert.That(details.Dishes[0].DishUnitName).IsEqualTo("грам");
        }
    }

    [Test]
    public async Task GetForEditAsync_ReturnsDtoWhenFoundAndNullWhenMissing()
    {
        var service = CreateService();
        var created = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var found = await service.GetForEditAsync(created.Value);
        var missing = await service.GetForEditAsync(9999);

        await Assert.That(found).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(found!.Id).IsEqualTo(created.Value);
            await Assert.That(found.PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 1));
            await Assert.That(found.PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 7));
            await Assert.That(missing).IsNull();
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsNotFoundForMissingPlanAndRejectsInvalidDateRange()
    {
        var service = CreateService();
        var created = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var missing = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = 9999,
            PlanStartDate = new DateOnly(2026, 12, 10),
            PlanEndDate = new DateOnly(2026, 12, 15)
        });
        var invalidRange = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = created.Value,
            PlanStartDate = new DateOnly(2026, 12, 10),
            PlanEndDate = new DateOnly(2026, 12, 5)
        });
        var persisted = await db.Context.MenuPlans.AsNoTracking().SingleAsync(p => p.Id == created.Value);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(invalidRange.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 1));
            await Assert.That(persisted.PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 7));
        }
    }

    [Test]
    public async Task DeleteAsync_RemovesExistingPlanAndReturnsNotFoundForMissing()
    {
        var service = CreateService();
        var created = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 7)
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var missing = await service.DeleteAsync(9999);
        var deleted = await service.DeleteAsync(created.Value);
        var persisted = await db.Context.MenuPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == created.Value);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(deleted.IsSuccess).IsTrue();
            await Assert.That(persisted).IsNull();
        }
    }

    [Test]
    public async Task GetMenuDishesForEditAsync_ReturnsNullWhenMissingAndExcludesArchivedDishes()
    {
        var (category, unit) = await SeedCatalogLookupsAsync();
        var dish1 = new Dish { Name = "Цезар", Weight = 250m, Cost = 180m, CategoryId = category.Id, DishUnitId = unit.Id };
        var dish2 = new Dish { Name = "Грецький", Weight = 220m, Cost = 160m, CategoryId = category.Id, DishUnitId = unit.Id };
        var archivedDish = new Dish { Name = "Архівний", Weight = 150m, Cost = 90m, CategoryId = category.Id, DishUnitId = unit.Id, IsArchived = true };
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10),
            Dishes = [dish1]
        };
        db.Context.AddRange(dish1, dish2, archivedDish, plan);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missing = await service.GetMenuDishesForEditAsync(9999);
        var editDto = await service.GetMenuDishesForEditAsync(plan.Id);

        await Assert.That(editDto).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(editDto!.MenuId).IsEqualTo(plan.Id);
            await Assert.That(editDto.PlanStartDate).IsEqualTo(new DateOnly(2026, 12, 1));
            await Assert.That(editDto.PlanEndDate).IsEqualTo(new DateOnly(2026, 12, 10));
            await Assert.That(editDto.AllDishes.Select(d => d.Name).ToArray())
                .IsEquivalentTo(["Грецький", "Цезар"], CollectionOrdering.Matching);
            await Assert.That(editDto.SelectedDishIds)
                .IsEquivalentTo([dish1.Id], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task UpdateMenuDishesAsync_ReturnsNotFoundWhenMissingAndIgnoresArchivedOrUnknownDishes()
    {
        var (category, unit) = await SeedCatalogLookupsAsync();
        var dish1 = new Dish { Name = "Цезар", Weight = 250m, Cost = 180m, CategoryId = category.Id, DishUnitId = unit.Id };
        var dish2 = new Dish { Name = "Грецький", Weight = 220m, Cost = 160m, CategoryId = category.Id, DishUnitId = unit.Id };
        var archivedDish = new Dish { Name = "Архівний", Weight = 150m, Cost = 90m, CategoryId = category.Id, DishUnitId = unit.Id, IsArchived = true };
        db.Context.Dishes.AddRange(dish1, dish2, archivedDish);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var plan = await service.CreateAsync(new MenuPlanEditDto
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10)
        });
        await Assert.That(plan.IsSuccess).IsTrue();
        await service.UpdateMenuDishesAsync(plan.Value, [dish1.Id]);

        var missingResult = await service.UpdateMenuDishesAsync(9999, [dish1.Id]);
        var updateResult = await service.UpdateMenuDishesAsync(plan.Value, [dish2.Id, dish2.Id, archivedDish.Id, 9999]);
        var persisted = await db.Context.MenuPlans
            .AsNoTracking()
            .Include(p => p.Dishes)
            .SingleAsync(p => p.Id == plan.Value);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(updateResult.IsSuccess).IsTrue();
            await Assert.That(persisted.Dishes.Select(d => d.Id).ToArray())
                .IsEquivalentTo([dish2.Id], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetActiveMenuDishesAsync_MatchesInclusiveBoundariesExcludesArchivedAndOrdersByCategoryThenName()
    {
        var catB = new Category { Name = "Салати" };
        var catA = new Category { Name = "Десерти" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(catB, catA, unit);
        await db.Context.SaveChangesAsync();

        var salad = new Dish { Name = "Цезар", Weight = 250m, Cost = 180m, CategoryId = catB.Id, DishUnitId = unit.Id };
        var dessertB = new Dish { Name = "Тірамісу", Weight = 150m, Cost = 140m, CategoryId = catA.Id, DishUnitId = unit.Id };
        var dessertA = new Dish { Name = "Медовик", Weight = 160m, Cost = 130m, CategoryId = catA.Id, DishUnitId = unit.Id };
        var archived = new Dish { Name = "Архівний десерт", Weight = 100m, Cost = 90m, CategoryId = catA.Id, DishUnitId = unit.Id, IsArchived = true };
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10),
            Dishes = [salad, dessertB, dessertA, archived]
        };
        db.Context.AddRange(salad, dessertB, dessertA, archived, plan);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var onStart = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 1));
        var onEnd = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 10));
        var beforeStart = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 11, 30));
        var afterEnd = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 11));

        using (Assert.Multiple())
        {
            await Assert.That(onStart.Select(d => d.Name).ToArray())
                .IsEquivalentTo(["Медовик", "Тірамісу", "Цезар"], CollectionOrdering.Matching);
            await Assert.That(onEnd.Select(d => d.Name).ToArray())
                .IsEquivalentTo(["Медовик", "Тірамісу", "Цезар"], CollectionOrdering.Matching);
            await Assert.That(beforeStart).IsEmpty();
            await Assert.That(afterEnd).IsEmpty();
        }
    }

    [Test]
    public async Task UpdateAsync_DetectsStaleVersionConflict()
    {
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 5),
            Version = 7u
        };
        db.Context.MenuPlans.Add(plan);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var result = await service.UpdateAsync(new MenuPlanEditDto
        {
            Id = plan.Id,
            Version = 2u,
            PlanStartDate = new DateOnly(2026, 12, 2),
            PlanEndDate = new DateOnly(2026, 12, 6)
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
    }

    [Test]
    public async Task UpdateMenuDishesAsync_DetectsStaleVersionConflict_And_GetActiveMenuDishesExcludesArchivedIngredients()
    {
        var (category, unit) = await SeedCatalogLookupsAsync();
        var ingUnit = new IngredientUnit { Name = "кг" };
        db.Context.IngredientUnits.Add(ingUnit);
        await db.Context.SaveChangesAsync();

        var activeIng = new Ingredient { Name = "Томат", Count = 5m, DeliveryDate = new DateOnly(2026, 12, 1), IngredientUnitId = ingUnit.Id };
        var archivedIng = new Ingredient { Name = "Трюфель", Count = 1m, DeliveryDate = new DateOnly(2026, 12, 1), IngredientUnitId = ingUnit.Id, IsArchived = true };
        var okDish = new Dish { Name = "Грецький", Weight = 200m, Cost = 100m, CategoryId = category.Id, DishUnitId = unit.Id, RecipeItems = [new RecipeItem { Ingredient = activeIng, Quantity = 0.2m }] };
        var badDish = new Dish { Name = "Трюфельний", Weight = 200m, Cost = 500m, CategoryId = category.Id, DishUnitId = unit.Id, RecipeItems = [new RecipeItem { Ingredient = archivedIng, Quantity = 0.1m }] };
        var plan = new MenuPlan
        {
            PlanStartDate = new DateOnly(2026, 12, 1),
            PlanEndDate = new DateOnly(2026, 12, 10),
            Version = 6u,
            Dishes = [okDish, badDish]
        };
        db.Context.AddRange(activeIng, archivedIng, okDish, badDish, plan);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var staleDishes = await service.UpdateMenuDishesAsync(plan.Id, [okDish.Id], version: 2u);
        var activeDishes = await service.GetActiveMenuDishesAsync(new DateOnly(2026, 12, 5));

        using (Assert.Multiple())
        {
            await Assert.That(staleDishes.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(activeDishes.Select(d => d.Id)).Contains(okDish.Id);
            await Assert.That(activeDishes.Select(d => d.Id)).DoesNotContain(badDish.Id);
        }
    }
}
