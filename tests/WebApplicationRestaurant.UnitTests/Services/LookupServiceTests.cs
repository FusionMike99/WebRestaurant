using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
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
}
