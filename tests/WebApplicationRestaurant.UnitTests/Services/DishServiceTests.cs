using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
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
    public async Task UpdateRecipeAsync_RejectsNonPositiveQuantity()
    {
        var (dishId, ing1, _) = await SeedDishWithIngredientsAsync();
        var service = CreateService();

        var result = await service.UpdateRecipeAsync(dishId,
        [
            new RecipeItemInputDto { IngredientId = ing1.Id, IsSelected = true, Quantity = 0m }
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
            new RecipeItemInputDto { IngredientId = ing2.Id, IsSelected = false, Quantity = 1m }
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

        var service = CreateService();

        var result = await service.ArchiveOrDeleteAsync(dish.Id);
        var persisted = await db.Context.Dishes.AsNoTracking().SingleAsync(d => d.Id == dish.Id);

        using (Assert.Multiple())
        {
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(persisted.IsArchived).IsTrue();
        }
    }
}
