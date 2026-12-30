using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class IngredientServiceTests(SqliteTestDb db)
{
    private readonly FakeRestaurantClock _clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));

    private IngredientService CreateService() =>
        new(db.Context, _clock, NullLogger<IngredientService>.Instance);

    private async Task<IngredientUnit> SeedUnitAsync()
    {
        var unit = new IngredientUnit { Name = "кілограм" };
        db.Context.IngredientUnits.Add(unit);
        await db.Context.SaveChangesAsync();
        return unit;
    }

    [Test]
    public async Task CreateAsync_RejectsNegativeCount()
    {
        var unit = await SeedUnitAsync();
        var service = CreateService();

        var result = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Борошно",
            Count = -1m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreateAsync_CreatesValidIngredientAndRejectsCaseInsensitiveDuplicate()
    {
        var unit = await SeedUnitAsync();
        var service = CreateService();

        var created = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Борошно",
            Count = 12.5m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });
        var duplicate = await service.CreateAsync(new IngredientEditDto
        {
            Name = "борошно",
            Count = 3m,
            DeliveryDate = new DateOnly(2026, 11, 26),
            IngredientUnitId = unit.Id
        });

        using (Assert.Multiple())
        {
            await Assert.That(created.IsSuccess).IsTrue();
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task GetPageAsync_ExcludesArchivedOrdersAlphabeticallyAndPaginates()
    {
        var unit = await SeedUnitAsync();
        db.Context.Ingredients.AddRange(
            new Ingredient { Name = "Цукор", Count = 4m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id },
            new Ingredient { Name = "Архівний", Count = 1m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id, IsArchived = true },
            new Ingredient { Name = "Борошно", Count = 10m, DeliveryDate = new DateOnly(2026, 11, 21), IngredientUnitId = unit.Id },
            new Ingredient { Name = "Масло", Count = 2.5m, DeliveryDate = new DateOnly(2026, 11, 22), IngredientUnitId = unit.Id });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page1 = await service.GetPageAsync(1, 2);
        var page2 = await service.GetPageAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(i => i.Name).ToArray())
                .IsEquivalentTo(["Борошно", "Масло"], CollectionOrdering.Matching);
            await Assert.That(page1.Items[0].Count).IsEqualTo(10m);
            await Assert.That(page1.Items[0].DeliveryDate).IsEqualTo(new DateOnly(2026, 11, 21));
            await Assert.That(page1.Items[0].IngredientUnitName).IsEqualTo("кілограм");
            await Assert.That(page2.Items.Select(i => i.Name).ToArray())
                .IsEquivalentTo(["Цукор"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetDetailsAsync_ReturnsActiveDtoAndNullForMissingOrArchived()
    {
        var unit = await SeedUnitAsync();
        var active = new Ingredient { Name = "Сіль", Count = 3.5m, DeliveryDate = new DateOnly(2026, 11, 24), IngredientUnitId = unit.Id };
        var archived = new Ingredient { Name = "Архівна сіль", Count = 1m, DeliveryDate = new DateOnly(2026, 11, 24), IngredientUnitId = unit.Id, IsArchived = true };
        db.Context.Ingredients.AddRange(active, archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var found = await service.GetDetailsAsync(active.Id);
        var missing = await service.GetDetailsAsync(9999);
        var archivedResult = await service.GetDetailsAsync(archived.Id);

        await Assert.That(found).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(found!.Id).IsEqualTo(active.Id);
            await Assert.That(found.Name).IsEqualTo("Сіль");
            await Assert.That(found.Count).IsEqualTo(3.5m);
            await Assert.That(found.DeliveryDate).IsEqualTo(new DateOnly(2026, 11, 24));
            await Assert.That(found.IngredientUnitName).IsEqualTo("кілограм");
            await Assert.That(missing).IsNull();
            await Assert.That(archivedResult).IsNull();
        }
    }

    [Test]
    public async Task GetForEditAsync_ReturnsActiveDtoAndNullForMissingOrArchived()
    {
        var unit = await SeedUnitAsync();
        var active = new Ingredient { Name = "Перець", Count = 0.5m, DeliveryDate = new DateOnly(2026, 11, 24), IngredientUnitId = unit.Id };
        var archived = new Ingredient { Name = "Архівний перець", Count = 1m, DeliveryDate = new DateOnly(2026, 11, 24), IngredientUnitId = unit.Id, IsArchived = true };
        db.Context.Ingredients.AddRange(active, archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var found = await service.GetForEditAsync(active.Id);
        var missing = await service.GetForEditAsync(9999);
        var archivedResult = await service.GetForEditAsync(archived.Id);

        await Assert.That(found).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(found!.Id).IsEqualTo(active.Id);
            await Assert.That(found.Name).IsEqualTo("Перець");
            await Assert.That(found.Count).IsEqualTo(0.5m);
            await Assert.That(found.DeliveryDate).IsEqualTo(new DateOnly(2026, 11, 24));
            await Assert.That(found.IngredientUnitId).IsEqualTo(unit.Id);
            await Assert.That(missing).IsNull();
            await Assert.That(archivedResult).IsNull();
        }
    }

    [Test]
    public async Task CreateAsync_RejectsBlankNameAndMissingOrArchivedUnit()
    {
        var archivedUnit = new IngredientUnit { Name = "архівна", IsArchived = true };
        db.Context.IngredientUnits.Add(archivedUnit);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var blankAndMissing = await service.CreateAsync(new IngredientEditDto
        {
            Name = "   ",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = 9999
        });
        var archivedUnitResult = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Молоко",
            Count = 2m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = archivedUnit.Id
        });

        using (Assert.Multiple())
        {
            await Assert.That(blankAndMissing.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(blankAndMissing.Errors).Count().IsEqualTo(2);
            await Assert.That(archivedUnitResult.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task CreateAsync_AllowsZeroCountAndTrimsName()
    {
        var unit = await SeedUnitAsync();
        var service = CreateService();

        var created = await service.CreateAsync(new IngredientEditDto
        {
            Name = "  Сіль  ",
            Count = 0m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });
        await Assert.That(created.IsSuccess).IsTrue();

        var persisted = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == created.Value);
        using (Assert.Multiple())
        {
            await Assert.That(persisted.Name).IsEqualTo("Сіль");
            await Assert.That(persisted.Count).IsEqualTo(0m);
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsNotFoundForMissingOrArchivedIngredient()
    {
        var unit = await SeedUnitAsync();
        var archived = new Ingredient { Name = "Архівний", Count = 1m, DeliveryDate = new DateOnly(2026, 11, 25), IngredientUnitId = unit.Id, IsArchived = true };
        db.Context.Ingredients.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missing = await service.UpdateAsync(new IngredientEditDto
        {
            Id = 9999,
            Name = "Новий",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });
        var archivedResult = await service.UpdateAsync(new IngredientEditDto
        {
            Id = archived.Id,
            Name = "Оновлений",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task UpdateAsync_RejectsValidationErrorsAndPreservesOriginalIngredient()
    {
        var unit = await SeedUnitAsync();
        var ing1 = new Ingredient { Name = "Борошно", Count = 5m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id };
        var ing2 = new Ingredient { Name = "Цукор", Count = 3m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id };
        db.Context.Ingredients.AddRange(ing1, ing2);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.UpdateAsync(new IngredientEditDto
        {
            Id = ing2.Id,
            Name = "борошно",
            Count = -2m,
            DeliveryDate = new DateOnly(2026, 11, 29),
            IngredientUnitId = unit.Id
        });
        var persisted = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ing2.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Count().IsEqualTo(2);
            await Assert.That(persisted.Name).IsEqualTo("Цукор");
            await Assert.That(persisted.Count).IsEqualTo(3m);
        }
    }

    [Test]
    public async Task UpdateAsync_UpdatesFieldsTrimsNameAndAllowsSelfCaseRename()
    {
        var unit1 = await SeedUnitAsync();
        var unit2 = new IngredientUnit { Name = "літр" };
        db.Context.IngredientUnits.Add(unit2);
        await db.Context.SaveChangesAsync();

        var ingredient = new Ingredient { Name = "молоко", Count = 4m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit1.Id };
        db.Context.Ingredients.Add(ingredient);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.UpdateAsync(new IngredientEditDto
        {
            Id = ingredient.Id,
            Name = "  МОЛОКО  ",
            Count = 8.25m,
            DeliveryDate = new DateOnly(2026, 12, 1),
            IngredientUnitId = unit2.Id
        });
        var persisted = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted.Name).IsEqualTo("МОЛОКО");
            await Assert.That(persisted.Count).IsEqualTo(8.25m);
            await Assert.That(persisted.DeliveryDate).IsEqualTo(new DateOnly(2026, 12, 1));
            await Assert.That(persisted.IngredientUnitId).IsEqualTo(unit2.Id);
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsConflictOnConcurrencyException()
    {
        var unit = await SeedUnitAsync();
        var ingredient = new Ingredient { Name = "Масло", Count = 2m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id };
        db.Context.Ingredients.Add(ingredient);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        db.FailNextSaveWithConcurrencyException();

        var result = await service.UpdateAsync(new IngredientEditDto
        {
            Id = ingredient.Id,
            Name = "Масло вершкове",
            Count = 5m,
            DeliveryDate = new DateOnly(2026, 11, 28),
            IngredientUnitId = unit.Id
        });
        var persisted = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(result.Errors).IsNotEmpty();
            await Assert.That(persisted.Name).IsEqualTo("Масло");
            await Assert.That(persisted.Count).IsEqualTo(2m);
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_ReturnsNotFoundForMissingOrArchivedIngredient()
    {
        var unit = await SeedUnitAsync();
        var archived = new Ingredient { Name = "Архівний", Count = 1m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id, IsArchived = true };
        db.Context.Ingredients.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missing = await service.ArchiveOrDeleteAsync(9999);
        var archivedResult = await service.ArchiveOrDeleteAsync(archived.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missing.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_BlocksWhenInOpenOrderIngredients_AndArchivesOnceClosedOrCancelled()
    {
        var unit = await SeedUnitAsync();
        var cooker = new User { Id = "cooker-1", UserName = "cooker1", Name = "Тарас", Surname = "Шевченко" };
        var ingredient = new Ingredient { Name = "Олія", Count = 10m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id };
        db.Context.AddRange(cooker, ingredient);
        await db.Context.SaveChangesAsync();

        var order = new OrderIngredients
        {
            CreateDate = new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero),
            OrderDate = new DateOnly(2026, 11, 25),
            Status = IngredientOrderStatus.Open,
            UserId = cooker.Id,
            Items = [new OrderIngredientsItem { IngredientId = ingredient.Id, Count = 5m }]
        };
        db.Context.OrderIngredients.Add(order);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var blockedWhileOpen = await service.ArchiveOrDeleteAsync(ingredient.Id);
        await Assert.That(blockedWhileOpen.Status).IsEqualTo(ResultStatus.ValidationError);

        await Assert.That(order.TryCancel()).IsTrue();
        await db.Context.SaveChangesAsync();

        var result = await service.ArchiveOrDeleteAsync(ingredient.Id);
        var persisted = await db.Context.Ingredients.AsNoTracking().FirstOrDefaultAsync(i => i.Id == ingredient.Id);

        await Assert.That(persisted).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted!.IsArchived).IsTrue();
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_ArchivesWhenReferencedByRecipeItem()
    {
        var ingredientUnit = await SeedUnitAsync();
        var category = new Category { Name = "Основні" };
        var dishUnit = new DishUnit { Name = "грам" };
        var ingredient = new Ingredient { Name = "Сир", Count = 5m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = ingredientUnit.Id };
        db.Context.AddRange(category, dishUnit, ingredient);
        await db.Context.SaveChangesAsync();

        db.Context.Dishes.Add(new Dish
        {
            Name = "Піца",
            Weight = 400m,
            Cost = 200m,
            CategoryId = category.Id,
            DishUnitId = dishUnit.Id,
            RecipeItems = [new RecipeItem { IngredientId = ingredient.Id, Quantity = 0.2m }]
        });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.ArchiveOrDeleteAsync(ingredient.Id);
        var persisted = await db.Context.Ingredients.AsNoTracking().FirstOrDefaultAsync(i => i.Id == ingredient.Id);

        await Assert.That(persisted).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted!.IsArchived).IsTrue();
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_HardDeletesWhenUnreferenced()
    {
        var unit = await SeedUnitAsync();
        var ingredient = new Ingredient { Name = "Базилік", Count = 1m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id };
        db.Context.Ingredients.Add(ingredient);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.ArchiveOrDeleteAsync(ingredient.Id);
        var persisted = await db.Context.Ingredients.AsNoTracking().FirstOrDefaultAsync(i => i.Id == ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted).IsNull();
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsConflictWhenClientVersionIsStale()
    {
        var unit = await SeedUnitAsync();
        var ingredient = new Ingredient { Name = "Вершки", Count = 2m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id, Version = 1u };
        db.Context.Ingredients.Add(ingredient);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var result = await service.UpdateAsync(new IngredientEditDto
        {
            Id = ingredient.Id,
            Version = 999u, // stale version != 1u in DB
            Name = "Вершки 33%",
            Count = 5m,
            DeliveryDate = new DateOnly(2026, 11, 28),
            IngredientUnitId = unit.Id
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.Conflict);
    }

    [Test]
    public async Task CreateAsync_AllowsReusingNameOfArchivedIngredient()
    {
        var unit = await SeedUnitAsync();
        db.Context.Ingredients.Add(new Ingredient
        {
            Name = "Перець чорний",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 1),
            IngredientUnitId = unit.Id,
            IsArchived = true
        });
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var created = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Перець чорний",
            Count = 3m,
            DeliveryDate = new DateOnly(2026, 11, 30),
            IngredientUnitId = unit.Id
        });

        await Assert.That(created.IsSuccess).IsTrue();
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_BlocksArchivingIngredientUsedInAwaitingOrder()
    {
        var unit = await SeedUnitAsync();
        var category = new Category { Name = "Перші" };
        var dishUnit = new DishUnit { Name = "порція" };
        var place = new Place { Number = 10 };
        var waiter = new User { Id = "w-ing", UserName = "wing", Name = "І", Surname = "П" };
        var ingredient = new Ingredient { Name = "Буряк", Count = 10m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = unit.Id };
        db.Context.AddRange(category, dishUnit, place, waiter, ingredient);
        await db.Context.SaveChangesAsync();

        var dish = new Dish
        {
            Name = "Борщ",
            Weight = 300m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = dishUnit.Id,
            RecipeItems = [new RecipeItem { IngredientId = ingredient.Id, Quantity = 0.2m }]
        };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        var order = new Order
        {
            CreateTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            PlaceId = place.Id,
            UserId = waiter.Id,
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 100m, Status = DishPreparationStatus.Awaiting }]
        };
        order.RecalculateAmount();
        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var result = await service.ArchiveOrDeleteAsync(ingredient.Id);
        var persisted = await db.Context.Ingredients.AsNoTracking().SingleAsync(i => i.Id == ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.IsArchived).IsFalse();
        }
    }

    [Test]
    public async Task IngredientService_RejectsExcessPrecision_RetainsArchivedUnit_AndChecksMenuPlanDates()
    {
        var unit = await SeedUnitAsync();
        var category = new Category { Name = "Основні" };
        var dishUnit = new DishUnit { Name = "грам" };
        var ingredient = new Ingredient
        {
            Name = "Спеція",
            Count = 1m,
            DeliveryDate = _clock.Today,
            IngredientUnitId = unit.Id,
            Version = 3u
        };
        db.Context.AddRange(category, dishUnit, ingredient);
        await db.Context.SaveChangesAsync();

        var dish = new Dish
        {
            Name = "Страва зі спецією",
            Weight = 200m,
            Cost = 120m,
            CategoryId = category.Id,
            DishUnitId = dishUnit.Id,
            RecipeItems = [new RecipeItem { IngredientId = ingredient.Id, Quantity = 0.01m }]
        };
        var activePlan = new MenuPlan
        {
            PlanStartDate = _clock.Today.AddDays(-1),
            PlanEndDate = _clock.Today.AddDays(1),
            Dishes = [dish]
        };
        db.Context.AddRange(dish, activePlan);
        unit.IsArchived = true;
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var badPrecision = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Надто точний",
            IngredientUnitId = unit.Id,
            Count = 1.2345m,
            DeliveryDate = _clock.Today
        });
        var retainArchivedUnit = await service.UpdateAsync(new IngredientEditDto
        {
            Id = ingredient.Id,
            Version = ingredient.Version,
            Name = "Спеція оновлена",
            IngredientUnitId = unit.Id,
            Count = 2.5m,
            DeliveryDate = _clock.Today
        });
        var blockedByActivePlan = await service.ArchiveOrDeleteAsync(ingredient.Id);

        activePlan.PlanStartDate = _clock.Today.AddDays(-10);
        activePlan.PlanEndDate = _clock.Today.AddDays(-2);
        await db.Context.SaveChangesAsync();
        var allowedAfterPlanEnds = await service.ArchiveOrDeleteAsync(ingredient.Id);

        using (Assert.Multiple())
        {
            await Assert.That(badPrecision.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(retainArchivedUnit.IsSuccess).IsTrue();
            await Assert.That(blockedByActivePlan.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(allowedAfterPlanEnds.IsSuccess).IsTrue();
        }
    }
}
