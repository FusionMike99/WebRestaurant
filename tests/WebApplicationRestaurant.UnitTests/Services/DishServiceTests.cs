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
public sealed class DishServiceTests(SqliteTestDb db)
{
    private DishService CreateService() =>
        new(db.Context, NullLogger<DishService>.Instance);

    private async Task<(int DishId, Ingredient Ing1, Ingredient Ing2)> SeedDishWithIngredientsAsync()
    {
        var category = new Category { Name = "Основні" };
        var dishUnit = new DishUnit { Name = "грам" };
        var ingredientUnit = new IngredientUnit { Name = "грам" };
        db.Context.AddRange(category, dishUnit, ingredientUnit);
        await db.Context.SaveChangesAsync();

        var ing1 = new Ingredient { Name = "Томат", Count = 10m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = ingredientUnit.Id };
        var ing2 = new Ingredient { Name = "Сир", Count = 5m, DeliveryDate = new DateOnly(2026, 11, 20), IngredientUnitId = ingredientUnit.Id };
        db.Context.AddRange(ing1, ing2);
        await db.Context.SaveChangesAsync();

        var create = await CreateService().CreateAsync(new DishEditDto
        {
            Name = "Маргарита",
            Weight = 450m,
            Cost = 220.50m,
            CategoryId = category.Id,
            DishUnitId = dishUnit.Id
        });
        await Assert.That(create.IsSuccess).IsTrue();

        return (create.Value, ing1, ing2);
    }

    [Test]
    [Arguments(0.0)]
    [Arguments(-0.5)]
    public async Task UpdateRecipeAsync_RejectsNonPositiveQuantity(double invalidQuantity)
    {
        var (dishId, ing1, _) = await SeedDishWithIngredientsAsync();
        var service = CreateService();

        var result = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = (decimal)invalidQuantity }
        ]);

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task UpdateRecipeAsync_SavesSelectedIngredientQuantities()
    {
        var (dishId, ing1, ing2) = await SeedDishWithIngredientsAsync();
        var service = CreateService();

        var result = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.250m },
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = true, Quantity = 0.150m }
        ]);

        await Assert.That(result.IsSuccess).IsTrue();

        var details = await service.GetDetailsAsync(dishId);
        await Assert.That(details).IsNotNull();

        using (Assert.Multiple())
        {
            await Assert.That(details!.RecipeItems).Count().IsEqualTo(2);
            await Assert.That(details.RecipeItems).Contains(r => r.IngredientId == ing1.Id && r.Quantity == 0.250m);
            await Assert.That(details.RecipeItems).Contains(r => r.IngredientId == ing2.Id && r.Quantity == 0.150m);
        }
    }

    [Test]
    public async Task UpdateRecipeAsync_RemovesUnselectedAndUpdatesRemainingIngredients()
    {
        var (dishId, ing1, ing2) = await SeedDishWithIngredientsAsync();
        var service = CreateService();
        await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.250m },
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = true, Quantity = 0.150m }
        ]);

        var result = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.300m },
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = false, Quantity = 0m }
        ]);

        await Assert.That(result.IsSuccess).IsTrue();

        var details = await service.GetDetailsAsync(dishId);
        await Assert.That(details).IsNotNull();
        var onlyItem = await Assert.That(details!.RecipeItems).HasSingleItem();

        using (Assert.Multiple())
        {
            await Assert.That(onlyItem.IngredientId).IsEqualTo(ing1.Id);
            await Assert.That(onlyItem.Quantity).IsEqualTo(0.300m);
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_ArchivesOrderedDishInsteadOfDeleting()
    {
        var category = new Category { Name = "Напої" };
        var dishUnit = new DishUnit { Name = "літр" };
        var place = new Place { Number = 1 };
        var waiter = new User { Id = "w1", UserName = "w1", Name = "Олег", Surname = "Іванов" };
        db.Context.AddRange(category, dishUnit, place, waiter);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "Лимонад", Weight = 0.5m, Cost = 75m, CategoryId = category.Id, DishUnitId = dishUnit.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        var order = new Order
        {
            CreateTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            PlaceId = place.Id,
            UserId = waiter.Id,
            Status = CustomerOrderStatus.Open,
            Items = [new OrderItem { DishId = dish.Id, Count = 1, UnitPrice = 75m }]
        };
        order.RecalculateAmount();
        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.ArchiveOrDeleteAsync(dish.Id);
        var persisted = await db.Context.Dishes.AsNoTracking().SingleAsync(d => d.Id == dish.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted.IsArchived).IsTrue();
        }
    }

    [Test]
    public async Task GetPageAsync_ExcludesArchivedOrdersAlphabeticallyAndProjectsLookupNames()
    {
        var category = new Category { Name = "Перші страви" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        db.Context.Dishes.AddRange(
            new Dish { Name = "Солянка", Weight = 350m, Cost = 160m, CategoryId = category.Id, DishUnitId = unit.Id },
            new Dish { Name = "Архівна страва", Weight = 200m, Cost = 90m, CategoryId = category.Id, DishUnitId = unit.Id, IsArchived = true },
            new Dish { Name = "Борщ", Weight = 300m, Cost = 140m, CategoryId = category.Id, DishUnitId = unit.Id },
            new Dish { Name = "Окрошка", Weight = 320m, Cost = 130m, CategoryId = category.Id, DishUnitId = unit.Id });
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var page1 = await service.GetPageAsync(1, 2);
        var page2 = await service.GetPageAsync(2, 2);

        using (Assert.Multiple())
        {
            await Assert.That(page1.TotalCount).IsEqualTo(3);
            await Assert.That(page1.Items.Select(d => d.Name).ToArray())
                .IsEquivalentTo(["Борщ", "Окрошка"], CollectionOrdering.Matching);
            await Assert.That(page1.Items[0].CategoryName).IsEqualTo("Перші страви");
            await Assert.That(page1.Items[0].DishUnitName).IsEqualTo("грам");
            await Assert.That(page1.Items[0].Weight).IsEqualTo(300m);
            await Assert.That(page1.Items[0].Cost).IsEqualTo(140m);
            await Assert.That(page2.Items.Select(d => d.Name).ToArray())
                .IsEquivalentTo(["Солянка"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GetDetailsAsync_ReturnsNullForMissingOrArchivedDishAndOrdersRecipeItemsByName()
    {
        var (dishId, ing1, ing2) = await SeedDishWithIngredientsAsync();
        var archivedDish = new Dish
        {
            Name = "Архівна піца",
            Weight = 400m,
            Cost = 200m,
            CategoryId = (await db.Context.Categories.FirstAsync()).Id,
            DishUnitId = (await db.Context.DishUnits.FirstAsync()).Id,
            IsArchived = true
        };
        db.Context.Dishes.Add(archivedDish);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        // ing1 = "Томат", ing2 = "Сир" -> ordered alphabetically should be ["Сир", "Томат"]
        await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.2m },
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = true, Quantity = 0.1m }
        ]);

        var details = await service.GetDetailsAsync(dishId);
        var missing = await service.GetDetailsAsync(9999);
        var archived = await service.GetDetailsAsync(archivedDish.Id);

        await Assert.That(details).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(missing).IsNull();
            await Assert.That(archived).IsNull();
            await Assert.That(details!.Id).IsEqualTo(dishId);
            await Assert.That(details.Name).IsEqualTo("Маргарита");
            await Assert.That(details.Weight).IsEqualTo(450m);
            await Assert.That(details.Cost).IsEqualTo(220.50m);
            await Assert.That(details.CategoryName).IsEqualTo("Основні");
            await Assert.That(details.DishUnitName).IsEqualTo("грам");
            await Assert.That(details.RecipeItems.Select(r => r.IngredientName).ToArray())
                .IsEquivalentTo(["Сир", "Томат"], CollectionOrdering.Matching);
            await Assert.That(details.RecipeItems[0].UnitName).IsEqualTo("грам");
            await Assert.That(details.RecipeItems[0].Quantity).IsEqualTo(0.1m);
        }
    }

    [Test]
    public async Task GetForEditAsync_ReturnsActiveDtoAndNullForMissingOrArchivedDish()
    {
        var (dishId, _, _) = await SeedDishWithIngredientsAsync();
        var categoryId = (await db.Context.Categories.FirstAsync()).Id;
        var unitId = (await db.Context.DishUnits.FirstAsync()).Id;
        var archivedDish = new Dish
        {
            Name = "Архівна",
            Weight = 100m,
            Cost = 50m,
            CategoryId = categoryId,
            DishUnitId = unitId,
            IsArchived = true
        };
        db.Context.Dishes.Add(archivedDish);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var activeDto = await service.GetForEditAsync(dishId);
        var missingDto = await service.GetForEditAsync(9999);
        var archivedDto = await service.GetForEditAsync(archivedDish.Id);

        await Assert.That(activeDto).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(activeDto!.Id).IsEqualTo(dishId);
            await Assert.That(activeDto.Name).IsEqualTo("Маргарита");
            await Assert.That(activeDto.Weight).IsEqualTo(450m);
            await Assert.That(activeDto.Cost).IsEqualTo(220.50m);
            await Assert.That(activeDto.CategoryId).IsEqualTo(categoryId);
            await Assert.That(activeDto.DishUnitId).IsEqualTo(unitId);
            await Assert.That(missingDto).IsNull();
            await Assert.That(archivedDto).IsNull();
        }
    }

    [Test]
    public async Task CreateAsync_AggregatesAllFieldValidationErrors()
    {
        var service = CreateService();

        var result = await service.CreateAsync(new DishEditDto
        {
            Name = "   ",
            Weight = 0m,
            Cost = -10m,
            CategoryId = 999,
            DishUnitId = 888
        });
        var dishCount = await db.Context.Dishes.CountAsync();

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Count().IsEqualTo(5);
            await Assert.That(dishCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task CreateAsync_RejectsNegativeWeight()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.CreateAsync(new DishEditDto
        {
            Name = "Салат",
            Weight = -1m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = unit.Id
        });
        var dishCount = await db.Context.Dishes.AsNoTracking().CountAsync();

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).HasSingleItem();
            await Assert.That(dishCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task CreateAsync_RejectsArchivedCategoryArchivedUnitAndCaseInsensitiveDuplicate()
    {
        var activeCategory = new Category { Name = "Основні" };
        var archivedCategory = new Category { Name = "Архівна категорія", IsArchived = true };
        var activeUnit = new DishUnit { Name = "грам" };
        var archivedUnit = new DishUnit { Name = "архівна одиниця", IsArchived = true };
        db.Context.AddRange(activeCategory, archivedCategory, activeUnit, archivedUnit);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var first = await service.CreateAsync(new DishEditDto
        {
            Name = "Паста",
            Weight = 300m,
            Cost = 180m,
            CategoryId = activeCategory.Id,
            DishUnitId = activeUnit.Id
        });
        await Assert.That(first.IsSuccess).IsTrue();

        var invalid = await service.CreateAsync(new DishEditDto
        {
            Name = "ПАСТА",
            Weight = 250m,
            Cost = 150m,
            CategoryId = archivedCategory.Id,
            DishUnitId = archivedUnit.Id
        });

        using (Assert.Multiple())
        {
            await Assert.That(invalid.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(invalid.Errors).Count().IsEqualTo(3);
        }
    }

    [Test]
    public async Task CreateAsync_AllowsZeroCostAndTrimsName()
    {
        var category = new Category { Name = "Компліменти" };
        var unit = new DishUnit { Name = "мл" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.CreateAsync(new DishEditDto
        {
            Name = "  Вода негазована  ",
            Weight = 250m,
            Cost = 0m,
            CategoryId = category.Id,
            DishUnitId = unit.Id
        });
        await Assert.That(result.IsSuccess).IsTrue();

        var persisted = await db.Context.Dishes.AsNoTracking().SingleAsync(d => d.Id == result.Value);
        using (Assert.Multiple())
        {
            await Assert.That(persisted.Name).IsEqualTo("Вода негазована");
            await Assert.That(persisted.Cost).IsEqualTo(0m);
        }
    }

    [Test]
    public async Task UpdateAsync_ReturnsNotFoundForMissingOrArchivedDish()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var archived = new Dish
        {
            Name = "Архівна",
            Weight = 200m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = unit.Id,
            IsArchived = true
        };
        db.Context.Dishes.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingResult = await service.UpdateAsync(new DishEditDto
        {
            Id = 9999,
            Name = "Нова",
            Weight = 200m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = unit.Id
        });
        var archivedResult = await service.UpdateAsync(new DishEditDto
        {
            Id = archived.Id,
            Name = "Оновлена",
            Weight = 200m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = unit.Id
        });

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task UpdateAsync_RejectsValidationFailureAndPreservesPersistedDish()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var dish1 = new Dish { Name = "Борщ", Weight = 350m, Cost = 140m, CategoryId = category.Id, DishUnitId = unit.Id };
        var dish2 = new Dish { Name = "Уха", Weight = 300m, Cost = 160m, CategoryId = category.Id, DishUnitId = unit.Id };
        db.Context.Dishes.AddRange(dish1, dish2);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.UpdateAsync(new DishEditDto
        {
            Id = dish2.Id,
            Name = "борщ",
            Weight = 300m,
            Cost = -5m,
            CategoryId = category.Id,
            DishUnitId = unit.Id
        });
        var persisted = await db.Context.Dishes.AsNoTracking().SingleAsync(d => d.Id == dish2.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(result.Errors).Count().IsEqualTo(2);
            await Assert.That(persisted.Name).IsEqualTo("Уха");
            await Assert.That(persisted.Cost).IsEqualTo(160m);
        }
    }

    [Test]
    public async Task UpdateAsync_UpdatesFieldsTrimsNameAndAllowsSelfCaseRename()
    {
        var category1 = new Category { Name = "Основні" };
        var category2 = new Category { Name = "Спеціальні" };
        var unit1 = new DishUnit { Name = "грам" };
        var unit2 = new DishUnit { Name = "порція" };
        db.Context.AddRange(category1, category2, unit1, unit2);
        await db.Context.SaveChangesAsync();

        var dish = new Dish { Name = "паста", Weight = 300m, Cost = 180m, CategoryId = category1.Id, DishUnitId = unit1.Id };
        db.Context.Dishes.Add(dish);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var result = await service.UpdateAsync(new DishEditDto
        {
            Id = dish.Id,
            Name = "  ПАСТА  ",
            Weight = 350m,
            Cost = 210m,
            CategoryId = category2.Id,
            DishUnitId = unit2.Id
        });
        var persisted = await db.Context.Dishes.AsNoTracking().SingleAsync(d => d.Id == dish.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted.Name).IsEqualTo("ПАСТА");
            await Assert.That(persisted.Weight).IsEqualTo(350m);
            await Assert.That(persisted.Cost).IsEqualTo(210m);
            await Assert.That(persisted.CategoryId).IsEqualTo(category2.Id);
            await Assert.That(persisted.DishUnitId).IsEqualTo(unit2.Id);
        }
    }

    [Test]
    public async Task ArchiveOrDeleteAsync_ReturnsNotFoundForMissingOrArchivedAndHardDeletesUnordered()
    {
        var (dishId, _, _) = await SeedDishWithIngredientsAsync();
        var categoryId = (await db.Context.Categories.FirstAsync()).Id;
        var unitId = (await db.Context.DishUnits.FirstAsync()).Id;
        var archived = new Dish
        {
            Name = "Архівна",
            Weight = 150m,
            Cost = 80m,
            CategoryId = categoryId,
            DishUnitId = unitId,
            IsArchived = true
        };
        db.Context.Dishes.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingResult = await service.ArchiveOrDeleteAsync(9999);
        var archivedResult = await service.ArchiveOrDeleteAsync(archived.Id);
        var deleteResult = await service.ArchiveOrDeleteAsync(dishId);
        var deletedDish = await db.Context.Dishes.AsNoTracking().FirstOrDefaultAsync(d => d.Id == dishId);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(deleteResult.IsSuccess).IsTrue();
            await Assert.That(deletedDish).IsNull();
        }
    }

    [Test]
    public async Task GetRecipeForEditAsync_ReturnsNullForMissingOrArchivedDish()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var archived = new Dish
        {
            Name = "Архівна",
            Weight = 200m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = unit.Id,
            IsArchived = true
        };
        db.Context.Dishes.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingResult = await service.GetRecipeForEditAsync(9999);
        var archivedResult = await service.GetRecipeForEditAsync(archived.Id);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult).IsNull();
            await Assert.That(archivedResult).IsNull();
        }
    }

    [Test]
    public async Task GetRecipeForEditAsync_ExcludesArchivedIngredientsAndMarksExistingSelections()
    {
        var (dishId, ing1, ing2) = await SeedDishWithIngredientsAsync();
        var archivedIngredient = new Ingredient
        {
            Name = "Архівний інгредієнт",
            Count = 2m,
            DeliveryDate = new DateOnly(2026, 11, 20),
            IngredientUnitId = ing1.IngredientUnitId,
            IsArchived = true
        };
        db.Context.Ingredients.Add(archivedIngredient);
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.35m }
        ]);

        var recipeEdit = await service.GetRecipeForEditAsync(dishId);

        await Assert.That(recipeEdit).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(recipeEdit!.DishId).IsEqualTo(dishId);
            await Assert.That(recipeEdit.DishName).IsEqualTo("Маргарита");
            await Assert.That(recipeEdit.Items.Select(i => i.IngredientName).ToArray())
                .IsEquivalentTo(["Сир", "Томат"], CollectionOrdering.Matching);
            await Assert.That(recipeEdit.Items[0].IngredientId).IsEqualTo(ing2.Id);
            await Assert.That(recipeEdit.Items[0].IsSelected).IsFalse();
            await Assert.That(recipeEdit.Items[0].Quantity).IsEqualTo(1m);
            await Assert.That(recipeEdit.Items[1].IngredientId).IsEqualTo(ing1.Id);
            await Assert.That(recipeEdit.Items[1].IsSelected).IsTrue();
            await Assert.That(recipeEdit.Items[1].Quantity).IsEqualTo(0.35m);
        }
    }

    [Test]
    public async Task UpdateRecipeAsync_ReturnsNotFoundForMissingOrArchivedDish()
    {
        var category = new Category { Name = "Основні" };
        var unit = new DishUnit { Name = "грам" };
        db.Context.AddRange(category, unit);
        await db.Context.SaveChangesAsync();

        var archived = new Dish
        {
            Name = "Архівна",
            Weight = 200m,
            Cost = 100m,
            CategoryId = category.Id,
            DishUnitId = unit.Id,
            IsArchived = true
        };
        db.Context.Dishes.Add(archived);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var missingResult = await service.UpdateRecipeAsync(9999, []);
        var archivedResult = await service.UpdateRecipeAsync(archived.Id, []);

        using (Assert.Multiple())
        {
            await Assert.That(missingResult.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(archivedResult.Status).IsEqualTo(ResultStatus.NotFound);
        }
    }

    [Test]
    public async Task UpdateRecipeAsync_RejectsNewlySelectedArchivedOrUnknownIngredients_AndUsesLastDuplicateQuantity()
    {
        var (dishId, ing1, _) = await SeedDishWithIngredientsAsync();
        var archivedIngredient = new Ingredient
        {
            Name = "Архівний",
            Count = 1m,
            DeliveryDate = new DateOnly(2026, 11, 20),
            IngredientUnitId = ing1.IngredientUnitId,
            IsArchived = true
        };
        db.Context.Ingredients.Add(archivedIngredient);
        await db.Context.SaveChangesAsync();

        var service = CreateService();

        var archivedReject = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = archivedIngredient.Id, IsSelected = true, Quantity = 0.5m }
        ]);
        var unknownReject = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = 9999, IsSelected = true, Quantity = 0.5m }
        ]);
        var duplicateResult = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.2m },
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.5m }
        ]);

        var details = await service.GetDetailsAsync(dishId);
        await Assert.That(details).IsNotNull();
        var onlyItem = await Assert.That(details!.RecipeItems).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(archivedReject.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(unknownReject.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(duplicateResult.IsSuccess).IsTrue();
            await Assert.That(onlyItem.IngredientId).IsEqualTo(ing1.Id);
            await Assert.That(onlyItem.Quantity).IsEqualTo(0.5m);
        }
    }

    [Test]
    public async Task GetDetailsAsync_IncludeArchived_ReturnsArchivedDishAndUpdateDetectsStaleVersion()
    {
        var (dishId, _, _) = await SeedDishWithIngredientsAsync();
        var dish = await db.Context.Dishes.FindAsync(dishId);
        dish!.Version = 5u;
        dish.IsArchived = true;
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var hiddenDetails = await service.GetDetailsAsync(dishId);
        var archivedDetails = await service.GetDetailsAsync(dishId, includeArchived: true);

        dish.IsArchived = false;
        await db.Context.SaveChangesAsync();
        var staleUpdate = await service.UpdateAsync(new DishEditDto
        {
            Id = dishId,
            Version = 1u,
            Name = dish.Name,
            CategoryId = dish.CategoryId,
            DishUnitId = dish.DishUnitId,
            Weight = dish.Weight,
            Cost = dish.Cost
        });

        using (Assert.Multiple())
        {
            await Assert.That(hiddenDetails).IsNull();
            await Assert.That(archivedDetails).IsNotNull();
            await Assert.That(staleUpdate.Status).IsEqualTo(ResultStatus.Conflict);
        }
    }

    [Test]
    public async Task UpdateRecipeAsync_PreservesAlreadySelectedArchivedIngredient()
    {
        var (dishId, ing1, _) = await SeedDishWithIngredientsAsync();
        db.Context.RecipeItems.Add(new RecipeItem { DishId = dishId, IngredientId = ing1.Id, Quantity = 0.25m });
        ing1.IsArchived = true;
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var editDto = await service.GetRecipeForEditAsync(dishId);
        var archivedEntry = editDto!.Items.Single(i => i.IngredientId == ing1.Id);

        var updateResult = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.35m }
        ]);
        var updatedDetails = await service.GetDetailsAsync(dishId);

        using (Assert.Multiple())
        {
            await Assert.That(archivedEntry.IsArchivedIngredient).IsTrue();
            await Assert.That(archivedEntry.IsSelected).IsTrue();
            await Assert.That(updateResult.IsSuccess).IsTrue();
            await Assert.That(updatedDetails!.RecipeItems.Single(r => r.IngredientId == ing1.Id).Quantity).IsEqualTo(0.35m);
        }
    }

    [Test]
    public async Task DishService_RejectsExcessPrecision_RetainsArchivedLookups_AndDetectsStaleRecipeVersion()
    {
        var (dishId, ing1, _) = await SeedDishWithIngredientsAsync();
        var dish = await db.Context.Dishes.SingleAsync(d => d.Id == dishId);
        var category = await db.Context.Categories.SingleAsync(c => c.Id == dish.CategoryId);
        var unit = await db.Context.DishUnits.SingleAsync(u => u.Id == dish.DishUnitId);
        category.IsArchived = true;
        unit.IsArchived = true;
        dish.Version = 9u;
        await db.Context.SaveChangesAsync();

        var service = CreateService();
        var badWeight = await service.CreateAsync(new DishEditDto
        {
            Name = "Точність ваги",
            CategoryId = category.Id,
            DishUnitId = unit.Id,
            Weight = 1.2345m,
            Cost = 100m
        });
        var badCost = await service.CreateAsync(new DishEditDto
        {
            Name = "Точність ціни",
            CategoryId = category.Id,
            DishUnitId = unit.Id,
            Weight = 100m,
            Cost = 10.123m
        });
        var retainArchived = await service.UpdateAsync(new DishEditDto
        {
            Id = dish.Id,
            Version = dish.Version,
            Name = "Оновлена з архівним довідником",
            CategoryId = category.Id,
            DishUnitId = unit.Id,
            Weight = 250m,
            Cost = 150.50m
        });
        var badRecipePrecision = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.0001m }
        ]);
        var staleRecipe = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0.5m }
        ], version: 2u);

        using (Assert.Multiple())
        {
            await Assert.That(badWeight.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(badCost.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(retainArchived.IsSuccess).IsTrue();
            await Assert.That(badRecipePrecision.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(staleRecipe.Status).IsEqualTo(ResultStatus.Conflict);
        }
    }
}
