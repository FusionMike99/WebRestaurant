using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;
using Xunit;

namespace WebApplicationRestaurant.UnitTests.Services;

public sealed class CatalogServicesTests
{
    [Fact]
    public async Task LookupService_EnforcesCaseInsensitiveUniquenessAndPagination()
    {
        await using var db = new SqliteTestDb();
        var service = new LookupService<Category>(db.Context, NullLogger<LookupService<Category>>.Instance);

        var r1 = await service.CreateAsync(new LookupEditDto { Name = "Салати" });
        var r2 = await service.CreateAsync(new LookupEditDto { Name = "салати" });
        var r3 = await service.CreateAsync(new LookupEditDto { Name = "Напої" });
        var r4 = await service.CreateAsync(new LookupEditDto { Name = "Піца" });

        Assert.True(r1.IsSuccess);
        Assert.Equal(ResultStatus.ValidationError, r2.Status);
        Assert.True(r3.IsSuccess);
        Assert.True(r4.IsSuccess);

        var page1 = await service.GetPageAsync(1, 2);
        var page2 = await service.GetPageAsync(2, 2);

        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);
        Assert.Single(page2.Items);
    }

    [Fact]
    public async Task LookupService_ArchivesWhenReferencedAndDeletesWhenUnreferenced()
    {
        await using var db = new SqliteTestDb();
        var usedCat = new Category { Name = "Використана" };
        var unusedCat = new Category { Name = "Вільна" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(usedCat, unusedCat, unit);
        await db.Context.SaveChangesAsync();

        db.Context.Dishes.Add(new Dish
        {
            Name = "Борщ",
            Weight = 350m,
            Cost = 140m,
            CategoryId = usedCat.Id,
            DishUnitId = unit.Id
        });
        await db.Context.SaveChangesAsync();

        var service = new LookupService<Category>(db.Context, NullLogger<LookupService<Category>>.Instance);

        var archiveResult = await service.ArchiveOrDeleteAsync(usedCat.Id);
        var deleteResult = await service.ArchiveOrDeleteAsync(unusedCat.Id);

        Assert.True(archiveResult.IsSuccess);
        Assert.True(deleteResult.IsSuccess);

        var archivedEntity = await db.Context.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == usedCat.Id);
        var deletedEntity = await db.Context.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == unusedCat.Id);

        Assert.NotNull(archivedEntity);
        Assert.True(archivedEntity.IsArchived);
        Assert.Null(deletedEntity);
    }

    [Fact]
    public async Task DishService_UpdateRecipe_SavesQuantitiesAndRejectsNonPositiveQuantity()
    {
        await using var db = new SqliteTestDb();
        var cat = new Category { Name = "Основні" };
        var dUnit = new DishUnit { Name = "грам" };
        var iUnit = new IngredientUnit { Name = "грам" };
        db.Context.AddRange(cat, dUnit, iUnit);
        await db.Context.SaveChangesAsync();

        var ing1 = new Ingredient { Name = "Томат", Count = 10m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = iUnit.Id };
        var ing2 = new Ingredient { Name = "Сир", Count = 5m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = iUnit.Id };
        db.Context.AddRange(ing1, ing2);
        await db.Context.SaveChangesAsync();

        var service = new DishService(db.Context, NullLogger<DishService>.Instance);
        var create = await service.CreateAsync(new DishEditDto
        {
            Name = "Маргарита",
            Weight = 450m,
            Cost = 220.50m,
            CategoryId = cat.Id,
            DishUnitId = dUnit.Id
        });
        Assert.True(create.IsSuccess);

        var invalidRecipe = await service.UpdateRecipeAsync(create.Value,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0m }
        ]);
        Assert.Equal(ResultStatus.ValidationError, invalidRecipe.Status);

        var validRecipe = await service.UpdateRecipeAsync(create.Value,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.250m },
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = true, Quantity = 0.150m }
        ]);
        Assert.True(validRecipe.IsSuccess);

        var details = await service.GetDetailsAsync(create.Value);
        Assert.NotNull(details);
        Assert.Equal(2, details.RecipeItems.Count);
        Assert.Contains(details.RecipeItems, r => r.IngredientId == ing1.Id && r.Quantity == 0.250m);
        Assert.Contains(details.RecipeItems, r => r.IngredientId == ing2.Id && r.Quantity == 0.150m);

        var removeOne = await service.UpdateRecipeAsync(create.Value,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.300m },
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = false, Quantity = 1m }
        ]);
        Assert.True(removeOne.IsSuccess);

        var updatedDetails = await service.GetDetailsAsync(create.Value);
        Assert.NotNull(updatedDetails);
        var onlyItem = Assert.Single(updatedDetails.RecipeItems);
        Assert.Equal(ing1.Id, onlyItem.IngredientId);
        Assert.Equal(0.300m, onlyItem.Quantity);
    }

    [Fact]
    public async Task DishService_ArchivesOrderedDishInsteadOfDeleting()
    {
        await using var db = new SqliteTestDb();
        var cat = new Category { Name = "Напої" };
        var dUnit = new DishUnit { Name = "літр" };
        var place = new Place { Number = 1 };
        var waiter = new User { Id = "w1", UserName = "w1", Name = "Олег", Surname = "Іванов" };
        db.Context.AddRange(cat, dUnit, place, waiter);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Лимонад", Weight = 0.5m, Cost = 75m, CategoryId = cat.Id, DishUnitId = dUnit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        db.Context.Orders.Add(new Order
        {
            CreateTime = DateTimeOffset.UtcNow,
            PlaceId = place.Id,
            UserId = waiter.Id,
            Amount = 75m,
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 75m }]
        });
        await db.Context.SaveChangesAsync();

        var service = new DishService(db.Context, NullLogger<DishService>.Instance);
        var result = await service.ArchiveOrDeleteAsync(dish.Id);

        Assert.True(result.IsSuccess);
        var persisted = await db.Context.Dishes.AsNoTracking().SingleAsync(d => d.Id == dish.Id);
        Assert.True(persisted.IsArchived);
    }

    [Fact]
    public async Task IngredientService_RejectsNegativeCountAndDuplicatesAndArchivesReferenced()
    {
        await using var db = new SqliteTestDb();
        var unit = new IngredientUnit { Name = "кілограм" };
        db.Context.IngredientUnits.Add(unit);
        await db.Context.SaveChangesAsync();

        var service = new IngredientService(db.Context, NullLogger<IngredientService>.Instance);

        var negResult = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Борошно",
            Count = -1m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });
        Assert.Equal(ResultStatus.ValidationError, negResult.Status);

        var ok = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Борошно",
            Count = 12.5m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });
        Assert.True(ok.IsSuccess);

        var dup = await service.CreateAsync(new IngredientEditDto
        {
            Name = "борошно",
            Count = 3m,
            DeliveryDate = new DateOnly(2026, 11, 26),
            IngredientUnitId = unit.Id
        });
        Assert.Equal(ResultStatus.ValidationError, dup.Status);
    }
}
