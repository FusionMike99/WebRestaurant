using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class LookupServiceTests(SqliteTestDb db)
{
    private LookupService<Category> CreateService() =>
        new(db.Context, NullLogger<LookupService<Category>>.Instance);

    [Test]
    public async Task CreateAsync_EnforcesCaseInsensitiveUniqueness()
    {
        var service = CreateService();

        var first = await service.CreateAsync(new LookupEditDto { Name = "Салати" });
        var duplicate = await service.CreateAsync(new LookupEditDto { Name = "салати" });

        using (Assert.Multiple())
        {
            await Assert.That(first.IsSuccess).IsTrue();
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }

    [Test]
    public async Task GetPageAsync_ReturnsExpectedPagesAndTotalCount()
    {
        var service = CreateService();
        await service.CreateAsync(new LookupEditDto { Name = "Салати" });
        await service.CreateAsync(new LookupEditDto { Name = "Напої" });
        await service.CreateAsync(new LookupEditDto { Name = "Піца" });

        var page1 = await service.GetPageAsync(1, 2);
        var page2 = await service.GetPageAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items).Count().IsEqualTo(2);
            await Assert.That(page2.Items).HasSingleItem();
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_ArchivesWhenReferenced()
    {
        var usedCategory = new Category { Name = "Використана" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(usedCategory, unit);
        await db.Context.SaveChangesAsync();

        db.Context.Dishes.Add(new Dish
        {
            Name = "Борщ",
            Weight = 350m,
            Cost = 140m,
            CategoryId = usedCategory.Id,
            DishUnitId = unit.Id
        });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.ArchiveOrDeleteAsync(usedCategory.Id);
        var archivedEntity = await db.Context.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == usedCategory.Id);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(archivedEntity).IsNotNull();
        await Assert.That(archivedEntity!.IsArchived).IsTrue();
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_DeletesWhenUnreferenced()
    {
        var unusedCategory = new Category { Name = "Вільна" };
        db.Context.Categories.Add(unusedCategory);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.ArchiveOrDeleteAsync(unusedCategory.Id);
        var deletedEntity = await db.Context.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == unusedCategory.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(deletedEntity).IsNull();
        }
    }

    [Test]
    public async Task GetPageAsync_ExcludesArchivedAndOrdersAlphabetically()
    {
        db.Context.Categories.AddRange(
            new Category { Name = "Ягоди", IsArchived = false },
            new Category { Name = "Архівна", IsArchived = true },
            new Category { Name = "Аперитиви", IsArchived = false },
            new Category { Name = "Бургери", IsArchived = false });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page = await service.GetPageAsync(1, 10);

        using (Assert.Multiple())
        {
            await Assert.That(page.TotalCount).IsEqualTo(3);
            await Assert.That(page.Items.Select(x => x.Name).ToArray())
                .IsEquivalentTo(["Аперитиви", "Бургери", "Ягоди"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetAllActiveAsync_ExcludesArchivedAndOrdersAlphabetically()
    {
        db.Context.Categories.AddRange(
            new Category { Name = "Супи", IsArchived = false },
            new Category { Name = "Архівна", IsArchived = true },
            new Category { Name = "Десерти", IsArchived = false });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var active = await service.GetAllActiveAsync();

        await Assert.That(active.Select(x => x.Name).ToArray())
            .IsEquivalentTo(["Десерти", "Супи"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task GetByIdAsync_ReturnsActiveEntityAndNullForMissingOrArchived()
    {
        var active = new Category { Name = "Гарніри", IsArchived = false };
        var archived = new Category { Name = "Стара категорія", IsArchived = true };
        db.Context.Categories.AddRange(active, archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var found = await service.GetByIdAsync(active.Id);
        var archivedResult = await service.GetByIdAsync(archived.Id);
        var missingResult = await service.GetByIdAsync(9999);

        await Assert.That(found).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(found!.Id).IsEqualTo(active.Id);
            await Assert.That(found.Name).IsEqualTo("Гарніри");
            await Assert.That(archivedResult).IsNull();
            await Assert.That(missingResult).IsNull();
        }
    }

    [Test]
    public async Task CreateAsync_RejectsBlankOrWhitespaceName()
    {
        var service = CreateService();

        var emptyResult = await service.CreateAsync(new LookupEditDto { Name = string.Empty });
        var whitespaceResult = await service.CreateAsync(new LookupEditDto { Name = "  \t " });
        var count = await db.Context.Categories.CountAsync();

        using (Assert.Multiple())
        {
            await Assert.That(emptyResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(whitespaceResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(count).IsEqualTo(0);
        }
    }

    [Test]
    public async Task CreateAsync_TrimsWhitespaceFromName()
    {
        var service = CreateService();

        var created = await service.CreateAsync(new LookupEditDto { Name = "  Десерти  " });
        await Assert.That(created.IsSuccess).IsTrue();

        var persisted = await db.Context.Categories.AsNoTracking().SingleAsync(c => c.Id == created.Value);
        await Assert.That(persisted.Name).IsEqualTo("Десерти");
    }

    [Test]
    public async Task UpdateAsync_RejectsBlankOrWhitespaceNameAndPreservesOriginal()
    {
        var entity = new Category { Name = "Напої" };
        db.Context.Categories.Add(entity);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var emptyResult = await service.UpdateAsync(new LookupEditDto { Id = entity.Id, Name = string.Empty });
        var whitespaceResult = await service.UpdateAsync(new LookupEditDto { Id = entity.Id, Name = "   " });
        var persisted = await db.Context.Categories.AsNoTracking().SingleAsync(c => c.Id == entity.Id);

        using (Assert.Multiple())
        {
            await Assert.That(emptyResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(whitespaceResult.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.Name).IsEqualTo("Напої");
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsNotFoundForMissingOrArchivedEntity()
    {
        var archived = new Category { Name = "Архівна", IsArchived = true };
        db.Context.Categories.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingResult = await service.UpdateAsync(new LookupEditDto { Id = 9999, Name = "Нова" });
        var archivedResult = await service.UpdateAsync(new LookupEditDto { Id = archived.Id, Name = "Оновлена" });

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task UpdateAsync_RejectsCaseInsensitiveDuplicateOfAnotherEntity()
    {
        var first = new Category { Name = "Салати" };
        var second = new Category { Name = "Супи" };
        db.Context.Categories.AddRange(first, second);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.UpdateAsync(new LookupEditDto { Id = second.Id, Name = "САЛАТИ" });
        var persisted = await db.Context.Categories.AsNoTracking().SingleAsync(c => c.Id == second.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(persisted.Name).IsEqualTo("Супи");
        }
    }

    [Test]
    public async Task UpdateAsync_TrimsAndUpdatesNameIncludingCaseOnlySelfRename()
    {
        var entity = new Category { Name = "салати" };
        db.Context.Categories.Add(entity);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var selfRename = await service.UpdateAsync(new LookupEditDto { Id = entity.Id, Name = "  САЛАТИ  " });
        var persistedAfterSelf = await db.Context.Categories.AsNoTracking().SingleAsync(c => c.Id == entity.Id);

        var rename = await service.UpdateAsync(new LookupEditDto { Id = entity.Id, Name = "  Свіжі салати  " });
        var persistedAfterRename = await db.Context.Categories.AsNoTracking().SingleAsync(c => c.Id == entity.Id);

        using (Assert.Multiple())
        {
            await Assert.That(selfRename.IsSuccess).IsTrue();
            await Assert.That(persistedAfterSelf.Name).IsEqualTo("САЛАТИ");
            await Assert.That(rename.IsSuccess).IsTrue();
            await Assert.That(persistedAfterRename.Name).IsEqualTo("Свіжі салати");
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_ReturnsNotFoundForMissingOrAlreadyArchivedEntity()
    {
        var archived = new Category { Name = "Архівна", IsArchived = true };
        db.Context.Categories.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingResult = await service.ArchiveOrDeleteAsync(9999);
        var archivedResult = await service.ArchiveOrDeleteAsync(archived.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_DishUnit_ArchivesWhenReferencedAndDeletesWhenUnreferenced()
    {
        var category = new Category { Name = "Основні" };
        var usedUnit = new DishUnit { Name = "грам" };
        var unusedUnit = new DishUnit { Name = "порція" };
        db.Context.AddRange(category, usedUnit, unusedUnit);
        await db.Context.SaveChangesAsync();

        db.Context.Dishes.Add(new Dish
        {
            Name = "Стейк",
            Weight = 300m,
            Cost = 450m,
            CategoryId = category.Id,
            DishUnitId = usedUnit.Id
        });
        await db.Context.SaveChangesAsync();

        var service = new LookupService<DishUnit>(db.Context, NullLogger<LookupService<DishUnit>>.Instance);

        var archiveResult = await service.ArchiveOrDeleteAsync(usedUnit.Id);
        var deleteResult = await service.ArchiveOrDeleteAsync(unusedUnit.Id);

        var persistedUsed = await db.Context.DishUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == usedUnit.Id);
        var persistedUnused = await db.Context.DishUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == unusedUnit.Id);

        await Assert.That(persistedUsed).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(archiveResult.IsSuccess).IsTrue();
            await Assert.That(persistedUsed!.IsArchived).IsTrue();
            await Assert.That(deleteResult.IsSuccess).IsTrue();
            await Assert.That(persistedUnused).IsNull();
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_IngredientUnit_ArchivesWhenReferencedAndDeletesWhenUnreferenced()
    {
        var usedUnit = new IngredientUnit { Name = "кілограм" };
        var unusedUnit = new IngredientUnit { Name = "упаковка" };
        db.Context.AddRange(usedUnit, unusedUnit);
        await db.Context.SaveChangesAsync();

        db.Context.Ingredients.Add(new Ingredient
        {
            Name = "Цукор",
            Count = 5m,
            DeliveryDate = new DateOnly(2026, 11, 20),
            IngredientUnitId = usedUnit.Id
        });
        await db.Context.SaveChangesAsync();

        var service = new LookupService<IngredientUnit>(db.Context, NullLogger<LookupService<IngredientUnit>>.Instance);

        var archiveResult = await service.ArchiveOrDeleteAsync(usedUnit.Id);
        var deleteResult = await service.ArchiveOrDeleteAsync(unusedUnit.Id);

        var persistedUsed = await db.Context.IngredientUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == usedUnit.Id);
        var persistedUnused = await db.Context.IngredientUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Id == unusedUnit.Id);

        await Assert.That(persistedUsed).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(archiveResult.IsSuccess).IsTrue();
            await Assert.That(persistedUsed!.IsArchived).IsTrue();
            await Assert.That(deleteResult.IsSuccess).IsTrue();
            await Assert.That(persistedUnused).IsNull();
        }
    }

    [Test]
    public async Task GetAllActiveIncludingAsync_IncludesArchivedSelectedItem()
    {
        var active = new Category { Name = "Активна" };
        var archived = new Category { Name = "Архівна", IsArchived = true };
        db.Context.AddRange(active, archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var items = await service.GetAllActiveIncludingAsync(archived.Id);

        using (Assert.Multiple())
        {
            await Assert.That(items.Select(i => i.Id)).Contains(active.Id);
            await Assert.That(items.Select(i => i.Id)).Contains(archived.Id);
        }
    }

    [Test]
    public async Task UpdateAsync_DetectsStaleVersionConflict_AndRecoversTrackerAfterDuplicateError()
    {
        var category = new Category { Name = "Супи", Version = 4u };
        db.Context.Categories.Add(category);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var stale = await service.UpdateAsync(new LookupEditDto { Id = category.Id, Version = 1u, Name = "Інші супи" });
        var duplicate = await service.CreateAsync(new LookupEditDto { Name = "супи" });
        var nextCreate = await service.CreateAsync(new LookupEditDto { Name = "Десерти" });

        using (Assert.Multiple())
        {
            await Assert.That(stale.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(nextCreate.IsSuccess).IsTrue();
        }
    }
}
