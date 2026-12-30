using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Services.Catalog;

public interface IDishService
{
    Task<PagedResult<DishListItemDto>> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<DishDetailsDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);
    Task<DishDetailsDto?> GetDetailsAsync(int id, bool includeArchived, CancellationToken cancellationToken = default);
    Task<DishEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(DishEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(DishEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> ArchiveOrDeleteAsync(int id, CancellationToken cancellationToken = default);
    Task<DishRecipeEditDto?> GetRecipeForEditAsync(int dishId, CancellationToken cancellationToken = default);
    Task<Result> UpdateRecipeAsync(int dishId, IReadOnlyCollection<RecipeItemInputDto> items, CancellationToken cancellationToken = default, uint? version = null);
}

public sealed class DishService(
    IApplicationDbContext context,
    ILogger<DishService> logger) : IDishService
{
    public async Task<PagedResult<DishListItemDto>> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.Dishes
            .AsNoTracking()
            .Where(d => !d.IsArchived)
            .OrderBy(d => d.Name)
            .ThenBy(d => d.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(d => new DishListItemDto(
                d.Id,
                d.Name,
                d.Weight,
                d.Cost,
                d.Category.Name,
                d.DishUnit.Name))
            .ToListAsync(cancellationToken);

        return new PagedResult<DishListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public Task<DishDetailsDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) =>
        GetDetailsAsync(id, includeArchived: false, cancellationToken);

    public async Task<DishDetailsDto?> GetDetailsAsync(
        int id,
        bool includeArchived,
        CancellationToken cancellationToken = default) =>
        await context.Dishes
            .AsNoTracking()
            .Where(d => d.Id == id && (includeArchived || !d.IsArchived))
            .Select(d => new DishDetailsDto(
                d.Id,
                d.Name,
                d.Weight,
                d.Cost,
                d.Category.Name,
                d.DishUnit.Name,
                d.RecipeItems
                    .OrderBy(r => r.Ingredient.Name)
                    .Select(r => new DishRecipeIngredientDto(
                        r.IngredientId,
                        r.Ingredient.Name,
                        r.Ingredient.IngredientUnit.Name,
                        r.Quantity))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<DishEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Dishes
            .AsNoTracking()
            .Where(d => d.Id == id && !d.IsArchived)
            .Select(d => new DishEditDto
            {
                Id = d.Id,
                Version = d.Version,
                Name = d.Name,
                Weight = d.Weight,
                Cost = d.Cost,
                CategoryId = d.CategoryId,
                DishUnitId = d.DishUnitId
            })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreateAsync(DishEditDto dto, CancellationToken cancellationToken = default)
    {
        var validation = await ValidateDishAsync(dto, currentDish: null, cancellationToken);
        if (!validation.IsSuccess)
        {
            return Result<int>.ValidationError(validation.Errors);
        }

        var dish = new Dish
        {
            Name = dto.Name.Trim(),
            Weight = dto.Weight,
            Cost = dto.Cost,
            CategoryId = dto.CategoryId,
            DishUnitId = dto.DishUnitId,
            IsArchived = false
        };

        context.Dishes.Add(dish);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError($"Страва з назвою «{dish.Name}» вже існує.");
        }

        logger.CatalogOperationCompleted(nameof(Dish), dish.Id, "created");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Dish)),
            new KeyValuePair<string, object?>("action", "created"));

        return Result<int>.Ok(dish.Id);
    }

    public async Task<Result> UpdateAsync(DishEditDto dto, CancellationToken cancellationToken = default)
    {
        var dish = await context.Dishes
            .FirstOrDefaultAsync(d => d.Id == dto.Id && !d.IsArchived, cancellationToken);
        if (dish is null)
        {
            return Result.NotFound();
        }

        var validation = await ValidateDishAsync(dto, dish, cancellationToken);
        if (!validation.IsSuccess)
        {
            return validation;
        }

        context.SetOriginalVersion(dish, dto.Version);

        dish.Name = dto.Name.Trim();
        dish.Weight = dto.Weight;
        dish.Cost = dto.Cost;
        dish.CategoryId = dto.CategoryId;
        dish.DishUnitId = dto.DishUnitId;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Страва була змінена іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.ValidationError($"Страва з назвою «{dish.Name}» вже існує.");
        }

        logger.CatalogOperationCompleted(nameof(Dish), dish.Id, "updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Dish)),
            new KeyValuePair<string, object?>("action", "updated"));

        return Result.Ok();
    }

    public async Task<Result> ArchiveOrDeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var dish = await context.Dishes
            .FirstOrDefaultAsync(d => d.Id == id && !d.IsArchived, cancellationToken);
        if (dish is null)
        {
            return Result.NotFound();
        }

        var isOrdered = await context.OrderItems
            .AsNoTracking()
            .AnyAsync(oi => oi.DishId == id, cancellationToken);

        if (isOrdered)
        {
            dish.IsArchived = true;
        }
        else
        {
            context.Dishes.Remove(dish);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Страва була змінена іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Страва щойно була використана в замовленні. Оновіть сторінку та повторіть дію для архівації.");
        }

        var op = isOrdered ? "archived" : "deleted";
        logger.CatalogOperationCompleted(nameof(Dish), id, op);
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Dish)),
            new KeyValuePair<string, object?>("action", op));

        return Result.Ok();
    }

    public async Task<DishRecipeEditDto?> GetRecipeForEditAsync(int dishId, CancellationToken cancellationToken = default)
    {
        var dish = await context.Dishes
            .AsNoTracking()
            .Where(d => d.Id == dishId && !d.IsArchived)
            .Select(d => new
            {
                d.Id,
                d.Version,
                d.Name,
                RecipeItems = d.RecipeItems.Select(r => new { r.IngredientId, r.Quantity }).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (dish is null)
        {
            return null;
        }

        var existingByIngredient = dish.RecipeItems.ToDictionary(r => r.IngredientId, r => r.Quantity);
        var existingIds = existingByIngredient.Keys.ToList();

        var allIngredients = await context.Ingredients
            .AsNoTracking()
            .Where(i => !i.IsArchived || existingIds.Contains(i.Id))
            .OrderBy(i => i.Name)
            .Select(i => new
            {
                i.Id,
                i.Name,
                i.IsArchived,
                UnitName = i.IngredientUnit.Name
            })
            .ToListAsync(cancellationToken);

        return new DishRecipeEditDto
        {
            DishId = dish.Id,
            Version = dish.Version,
            DishName = dish.Name,
            Items = allIngredients.Select(i => new RecipeItemInputDto
            {
                IngredientId = i.Id,
                IngredientName = i.Name,
                UnitName = i.UnitName,
                IsArchivedIngredient = i.IsArchived,
                IsSelected = existingByIngredient.ContainsKey(i.Id),
                Quantity = existingByIngredient.TryGetValue(i.Id, out var qty) ? qty : 1m
            }).ToList()
        };
    }

    public async Task<Result> UpdateRecipeAsync(
        int dishId,
        IReadOnlyCollection<RecipeItemInputDto> items,
        CancellationToken cancellationToken = default,
        uint? version = null)
    {
        var dish = await context.Dishes
            .Include(d => d.RecipeItems)
            .FirstOrDefaultAsync(d => d.Id == dishId && !d.IsArchived, cancellationToken);
        if (dish is null)
        {
            return Result.NotFound();
        }

        var selectedItems = items.Where(i => i.IsSelected).ToList();
        if (selectedItems.Any(i => !i.Quantity.HasValue || !QuantityValidation.IsValidFractionalQuantity(i.Quantity.Value, 100_000m)))
        {
            return Result.ValidationError("Кількість інгредієнта в рецепті має бути від 0.001 до 100000 (не більше 3 знаків після коми).");
        }

        var existingIds = dish.RecipeItems.Select(r => r.IngredientId).ToHashSet();
        var selectedIds = selectedItems.Select(i => i.IngredientId).Distinct().ToList();
        var validIngredientIds = selectedIds.Count == 0
            ? []
            : (await context.Ingredients
                .AsNoTracking()
                .Where(i => (!i.IsArchived || existingIds.Contains(i.Id)) && selectedIds.Contains(i.Id))
                .Select(i => i.Id)
                .ToListAsync(cancellationToken)).ToHashSet();

        var invalidIds = selectedIds.Where(id => !validIngredientIds.Contains(id)).ToList();
        if (invalidIds.Count > 0)
        {
            return Result.ValidationError("Один або кілька обраних інгредієнтів архівні або не існують.");
        }

        var desiredMap = selectedItems
            .GroupBy(i => i.IngredientId)
            .ToDictionary(g => g.Key, g => g.Last().Quantity!.Value);

        if (version.HasValue)
        {
            context.SetOriginalVersion(dish, version.Value);
        }

        dish.RecipeItems.RemoveAll(r => !desiredMap.ContainsKey(r.IngredientId));

        foreach (var existing in dish.RecipeItems)
        {
            existing.Quantity = desiredMap[existing.IngredientId];
        }

        foreach (var (ingredientId, quantity) in desiredMap)
        {
            if (!existingIds.Contains(ingredientId))
            {
                dish.RecipeItems.Add(new RecipeItem
                {
                    DishId = dish.Id,
                    IngredientId = ingredientId,
                    Quantity = quantity
                });
            }
        }

        dish.IncrementRevision();

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Рецепт або дані страви були змінені іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Один із інгредієнтів рецепта був змінений або видалений. Оновіть сторінку та спробуйте ще раз.");
        }

        logger.CatalogOperationCompleted(nameof(Dish), dish.Id, "recipe_updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Dish)),
            new KeyValuePair<string, object?>("action", "recipe_updated"));

        return Result.Ok();
    }

    private async Task<Result> ValidateDishAsync(DishEditDto dto, Dish? currentDish, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var name = dto.Name.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add("Назва страви є обов'язковою.");
        }

        if (dto.Weight < QuantityValidation.MinFractionalQuantity)
        {
            errors.Add("Вага має бути додатною.");
        }
        else if (!QuantityValidation.HasValidPrecision(dto.Weight, 3))
        {
            errors.Add("Вага може містити не більше 3 знаків після коми.");
        }

        if (dto.Cost < 0)
        {
            errors.Add("Вартість не може бути від'ємною.");
        }
        else if (!QuantityValidation.HasValidPrecision(dto.Cost, 2))
        {
            errors.Add("Вартість може містити не більше 2 знаків після коми.");
        }

        var isRetainedCategory = currentDish is not null && dto.CategoryId == currentDish.CategoryId;
        var categoryValid = isRetainedCategory
            ? await context.Categories.AsNoTracking().AnyAsync(c => c.Id == dto.CategoryId, cancellationToken)
            : await context.Categories.AsNoTracking().AnyAsync(c => c.Id == dto.CategoryId && !c.IsArchived, cancellationToken);
        if (!categoryValid)
        {
            errors.Add("Обрана категорія не існує.");
        }

        var isRetainedUnit = currentDish is not null && dto.DishUnitId == currentDish.DishUnitId;
        var unitValid = isRetainedUnit
            ? await context.DishUnits.AsNoTracking().AnyAsync(u => u.Id == dto.DishUnitId, cancellationToken)
            : await context.DishUnits.AsNoTracking().AnyAsync(u => u.Id == dto.DishUnitId && !u.IsArchived, cancellationToken);
        if (!unitValid)
        {
            errors.Add("Обрана одиниця виміру не існує.");
        }

        var excludeId = currentDish?.Id;
        var normalizedName = name.ToLowerInvariant();
        var duplicateExists = await context.Dishes.AsNoTracking()
            .AnyAsync(d => !d.IsArchived && d.Id != excludeId && d.NormalizedName == normalizedName, cancellationToken);
        if (duplicateExists)
        {
            errors.Add($"Страва з назвою «{name}» вже існує.");
        }

        return errors.Count == 0 ? Result.Ok() : Result.ValidationError(errors);
    }
}
