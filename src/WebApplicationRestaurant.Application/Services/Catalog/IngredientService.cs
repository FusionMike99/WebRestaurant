using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Services.Catalog;

public interface IIngredientService
{
    Task<PagedResult<IngredientListItemDto>> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<IngredientListItemDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);
    Task<IngredientEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(IngredientEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(IngredientEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> ArchiveOrDeleteAsync(int id, CancellationToken cancellationToken = default);
}

public sealed class IngredientService(
    IApplicationDbContext context,
    IRestaurantClock clock,
    ILogger<IngredientService> logger) : IIngredientService
{
    public async Task<PagedResult<IngredientListItemDto>> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.Ingredients
            .AsNoTracking()
            .Where(i => !i.IsArchived)
            .OrderBy(i => i.Name)
            .ThenBy(i => i.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(i => new IngredientListItemDto(
                i.Id,
                i.Name,
                i.Count,
                i.DeliveryDate,
                i.IngredientUnit.Name))
            .ToListAsync(cancellationToken);

        return new PagedResult<IngredientListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<IngredientListItemDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Ingredients
            .AsNoTracking()
            .Where(i => i.Id == id && !i.IsArchived)
            .Select(i => new IngredientListItemDto(
                i.Id,
                i.Name,
                i.Count,
                i.DeliveryDate,
                i.IngredientUnit.Name))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IngredientEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Ingredients
            .AsNoTracking()
            .Where(i => i.Id == id && !i.IsArchived)
            .Select(i => new IngredientEditDto
            {
                Id = i.Id,
                Version = i.Version,
                Name = i.Name,
                Count = i.Count,
                DeliveryDate = i.DeliveryDate,
                IngredientUnitId = i.IngredientUnitId
            })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreateAsync(IngredientEditDto dto, CancellationToken cancellationToken = default)
    {
        var validation = await ValidateAsync(dto, currentEntity: null, cancellationToken);
        if (!validation.IsSuccess)
        {
            return Result<int>.ValidationError(validation.Errors);
        }

        var ingredient = new Ingredient
        {
            Name = dto.Name.Trim(),
            DeliveryDate = dto.DeliveryDate!.Value,
            IngredientUnitId = dto.IngredientUnitId,
            IsArchived = false
        };
        ingredient.UpdateStock(dto.Count, dto.DeliveryDate.Value);

        context.Ingredients.Add(ingredient);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError($"Інгредієнт з назвою «{ingredient.Name}» вже існує.");
        }

        logger.CatalogOperationCompleted(nameof(Ingredient), ingredient.Id, "created");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Ingredient)),
            new KeyValuePair<string, object?>("action", "created"));

        return Result<int>.Ok(ingredient.Id);
    }

    public async Task<Result> UpdateAsync(IngredientEditDto dto, CancellationToken cancellationToken = default)
    {
        var ingredient = await context.Ingredients
            .FirstOrDefaultAsync(i => i.Id == dto.Id && !i.IsArchived, cancellationToken);
        if (ingredient is null)
        {
            return Result.NotFound();
        }

        var validation = await ValidateAsync(dto, ingredient, cancellationToken);
        if (!validation.IsSuccess)
        {
            return validation;
        }

        context.SetOriginalVersion(ingredient, dto.Version);

        ingredient.Name = dto.Name.Trim();
        ingredient.UpdateStock(dto.Count, dto.DeliveryDate!.Value);
        ingredient.IngredientUnitId = dto.IngredientUnitId;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Інгредієнт був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.ValidationError($"Інгредієнт з назвою «{ingredient.Name}» вже існує.");
        }

        logger.CatalogOperationCompleted(nameof(Ingredient), ingredient.Id, "updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Ingredient)),
            new KeyValuePair<string, object?>("action", "updated"));

        return Result.Ok();
    }

    public async Task<Result> ArchiveOrDeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var ingredient = await context.Ingredients
            .FirstOrDefaultAsync(i => i.Id == id && !i.IsArchived, cancellationToken);
        if (ingredient is null)
        {
            return Result.NotFound();
        }

        var inAwaitingOrder = await context.OrderItems
            .AsNoTracking()
            .AnyAsync(
                oi => oi.Status == Domain.Enums.DishPreparationStatus.Awaiting
                      && oi.Order.Status == Domain.Enums.CustomerOrderStatus.Open
                      && oi.Dish.RecipeItems.Any(r => r.IngredientId == id),
                cancellationToken);
        if (inAwaitingOrder)
        {
            return Result.ValidationError(
                "Неможливо видалити або архівувати інгредієнт, поки він входить до відкритих замовлень, що очікують приготування.");
        }

        var inOpenProcurementOrder = await context.OrderIngredientsItems
            .AsNoTracking()
            .AnyAsync(
                oi => oi.IngredientId == id
                      && oi.OrderIngredients.Status == Domain.Enums.IngredientOrderStatus.Open,
                cancellationToken);
        if (inOpenProcurementOrder)
        {
            return Result.ValidationError(
                "Неможливо видалити або архівувати інгредієнт, поки він входить до відкритих замовлень на закупку.");
        }

        var today = clock.Today;
        var inActiveOrFutureMenu = await context.MenuPlans
            .AsNoTracking()
            .AnyAsync(
                mp => mp.PlanEndDate >= today
                      && mp.Dishes.Any(d => !d.IsArchived && d.RecipeItems.Any(r => r.IngredientId == id)),
                cancellationToken);
        if (inActiveOrFutureMenu)
        {
            return Result.ValidationError(
                "Неможливо видалити або архівувати інгредієнт, поки він входить до рецептів страв активних або майбутніх планів меню.");
        }

        var isReferenced = await context.OrderIngredientsItems.AsNoTracking().AnyAsync(x => x.IngredientId == id, cancellationToken)
            || await context.RecipeItems.AsNoTracking().AnyAsync(x => x.IngredientId == id, cancellationToken);

        if (isReferenced)
        {
            ingredient.IsArchived = true;
        }
        else
        {
            context.Ingredients.Remove(ingredient);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Інгредієнт був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Інгредієнт щойно був доданий до рецепта або замовлення. Оновіть сторінку та повторіть дію для архівації.");
        }

        var op = isReferenced ? "archived" : "deleted";
        logger.CatalogOperationCompleted(nameof(Ingredient), id, op);
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(Ingredient)),
            new KeyValuePair<string, object?>("action", op));

        return Result.Ok();
    }

    private async Task<Result> ValidateAsync(IngredientEditDto dto, Ingredient? currentEntity, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var name = dto.Name.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add("Назва інгредієнта є обов'язковою.");
        }

        if (dto.Count < 0 || dto.Count > Ingredient.MaxStockCount)
        {
            errors.Add("Кількість не може бути від'ємною або перевищувати допустимий ліміт.");
        }
        else if (!QuantityValidation.HasValidPrecision(dto.Count, 3))
        {
            errors.Add("Кількість може містити не більше 3 знаків після коми.");
        }

        if (!dto.DeliveryDate.HasValue)
        {
            errors.Add("Дата доставки є обов'язковою.");
        }

        var isRetainedArchivedUnit = currentEntity is not null && dto.IngredientUnitId == currentEntity.IngredientUnitId;
        var unitValid = isRetainedArchivedUnit
            ? await context.IngredientUnits.AsNoTracking().AnyAsync(u => u.Id == dto.IngredientUnitId, cancellationToken)
            : await context.IngredientUnits.AsNoTracking().AnyAsync(u => u.Id == dto.IngredientUnitId && !u.IsArchived, cancellationToken);
        if (!unitValid)
        {
            errors.Add("Обрана одиниця виміру не існує.");
        }

        var excludeId = currentEntity?.Id;
        var normalizedName = name.ToLowerInvariant();
        var duplicateExists = await context.Ingredients.AsNoTracking()
            .AnyAsync(i => !i.IsArchived && i.Id != excludeId && i.NormalizedName == normalizedName, cancellationToken);
        if (duplicateExists)
        {
            errors.Add($"Інгредієнт з назвою «{name}» вже існує.");
        }

        return errors.Count == 0 ? Result.Ok() : Result.ValidationError(errors);
    }
}
