using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Services.MenuPlanning;

public interface IMenuPlanService
{
    Task<PagedResult<MenuPlanListItemDto>> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<MenuPlanDetailsDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);
    Task<MenuPlanEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(MenuPlanEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(MenuPlanEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default);
    Task<MenuDishesEditDto?> GetMenuDishesForEditAsync(int menuId, CancellationToken cancellationToken = default);
    Task<Result> UpdateMenuDishesAsync(int menuId, IReadOnlyCollection<int> dishIds, CancellationToken cancellationToken = default, uint? version = null);
    Task<IReadOnlyList<DishListItemDto>> GetActiveMenuDishesAsync(DateOnly date, CancellationToken cancellationToken = default);
}

public sealed class MenuPlanService(
    IApplicationDbContext context,
    ILogger<MenuPlanService> logger) : IMenuPlanService
{
    public async Task<PagedResult<MenuPlanListItemDto>> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.MenuPlans
            .AsNoTracking()
            .OrderByDescending(mp => mp.PlanStartDate)
            .ThenByDescending(mp => mp.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(mp => new MenuPlanListItemDto(
                mp.Id,
                mp.PlanStartDate,
                mp.PlanEndDate,
                mp.Dishes.Count(d => !d.IsArchived)))
            .ToListAsync(cancellationToken);

        return new PagedResult<MenuPlanListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<MenuPlanDetailsDto?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) =>
        await context.MenuPlans
            .AsNoTracking()
            .Where(mp => mp.Id == id)
            .Select(mp => new MenuPlanDetailsDto(
                mp.Id,
                mp.PlanStartDate,
                mp.PlanEndDate,
                mp.Dishes
                    .Where(d => !d.IsArchived)
                    .OrderBy(d => d.Name)
                    .Select(d => new DishListItemDto(
                        d.Id,
                        d.Name,
                        d.Weight,
                        d.Cost,
                        d.Category.Name,
                        d.DishUnit.Name))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<MenuPlanEditDto?> GetForEditAsync(int id, CancellationToken cancellationToken = default) =>
        await context.MenuPlans
            .AsNoTracking()
            .Where(mp => mp.Id == id)
            .Select(mp => new MenuPlanEditDto
            {
                Id = mp.Id,
                Version = mp.Version,
                PlanStartDate = mp.PlanStartDate,
                PlanEndDate = mp.PlanEndDate
            })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreateAsync(MenuPlanEditDto dto, CancellationToken cancellationToken = default)
    {
        if (!dto.PlanStartDate.HasValue || !dto.PlanEndDate.HasValue)
        {
            return Result<int>.ValidationError("Дати початку та закінчення плану є обов'язковими.");
        }

        var startDate = dto.PlanStartDate.Value;
        var endDate = dto.PlanEndDate.Value;

        var validation = await ValidateDatesAsync(startDate, endDate, excludeId: null, cancellationToken);
        if (!validation.IsSuccess)
        {
            return Result<int>.ValidationError(validation.Errors);
        }

        var plan = new MenuPlan
        {
            PlanStartDate = startDate,
            PlanEndDate = endDate
        };

        context.MenuPlans.Add(plan);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError("План меню перетинається з існуючими планами.");
        }

        logger.CatalogOperationCompleted(nameof(MenuPlan), plan.Id, "created");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(MenuPlan)),
            new KeyValuePair<string, object?>("action", "created"));

        return Result<int>.Ok(plan.Id);
    }

    public async Task<Result> UpdateAsync(MenuPlanEditDto dto, CancellationToken cancellationToken = default)
    {
        if (!dto.PlanStartDate.HasValue || !dto.PlanEndDate.HasValue)
        {
            return Result.ValidationError("Дати початку та закінчення плану є обов'язковими.");
        }

        var plan = await context.MenuPlans.FirstOrDefaultAsync(mp => mp.Id == dto.Id, cancellationToken);
        if (plan is null)
        {
            return Result.NotFound();
        }

        var startDate = dto.PlanStartDate.Value;
        var endDate = dto.PlanEndDate.Value;

        var validation = await ValidateDatesAsync(startDate, endDate, excludeId: dto.Id, cancellationToken);
        if (!validation.IsSuccess)
        {
            return validation;
        }

        context.SetOriginalVersion(plan, dto.Version);
        plan.PlanStartDate = startDate;
        plan.PlanEndDate = endDate;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("План меню був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.ValidationError("План меню перетинається з існуючими планами.");
        }

        logger.CatalogOperationCompleted(nameof(MenuPlan), plan.Id, "updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(MenuPlan)),
            new KeyValuePair<string, object?>("action", "updated"));

        return Result.Ok();
    }

    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var plan = await context.MenuPlans.FirstOrDefaultAsync(mp => mp.Id == id, cancellationToken);
        if (plan is null)
        {
            return Result.NotFound();
        }

        context.MenuPlans.Remove(plan);
        await context.SaveChangesAsync(cancellationToken);

        logger.CatalogOperationCompleted(nameof(MenuPlan), id, "deleted");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(MenuPlan)),
            new KeyValuePair<string, object?>("action", "deleted"));

        return Result.Ok();
    }

    public async Task<MenuDishesEditDto?> GetMenuDishesForEditAsync(int menuId, CancellationToken cancellationToken = default)
    {
        var plan = await context.MenuPlans
            .AsNoTracking()
            .Where(mp => mp.Id == menuId)
            .Select(mp => new
            {
                mp.Id,
                mp.Version,
                mp.PlanStartDate,
                mp.PlanEndDate,
                DishIds = mp.Dishes.Select(d => d.Id).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (plan is null)
        {
            return null;
        }

        var allDishes = await context.Dishes
            .AsNoTracking()
            .Where(d => !d.IsArchived)
            .OrderBy(d => d.Name)
            .Select(d => new DishListItemDto(
                d.Id,
                d.Name,
                d.Weight,
                d.Cost,
                d.Category.Name,
                d.DishUnit.Name))
            .ToListAsync(cancellationToken);

        return new MenuDishesEditDto
        {
            MenuId = plan.Id,
            Version = plan.Version,
            PlanStartDate = plan.PlanStartDate,
            PlanEndDate = plan.PlanEndDate,
            AllDishes = allDishes,
            SelectedDishIds = plan.DishIds
        };
    }

    public async Task<Result> UpdateMenuDishesAsync(
        int menuId,
        IReadOnlyCollection<int> dishIds,
        CancellationToken cancellationToken = default,
        uint? version = null)
    {
        var plan = await context.MenuPlans
            .Include(mp => mp.Dishes)
            .FirstOrDefaultAsync(mp => mp.Id == menuId, cancellationToken);
        if (plan is null)
        {
            return Result.NotFound();
        }

        if (version.HasValue)
        {
            context.SetOriginalVersion(plan, version.Value);
        }

        var distinctIds = dishIds.Distinct().ToList();
        var desiredDishes = distinctIds.Count == 0
            ? []
            : await context.Dishes
                .Where(d => !d.IsArchived && distinctIds.Contains(d.Id))
                .ToListAsync(cancellationToken);

        CollectionSyncHelper.SyncManyToMany(plan.Dishes, desiredDishes, d => d.Id);
        plan.IncrementRevision();

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("План меню був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Список страв був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }

        logger.CatalogOperationCompleted(nameof(MenuPlan), plan.Id, "dishes_updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", nameof(MenuPlan)),
            new KeyValuePair<string, object?>("action", "dishes_updated"));

        return Result.Ok();
    }

    public async Task<IReadOnlyList<DishListItemDto>> GetActiveMenuDishesAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var plan = await context.MenuPlans
            .AsNoTracking()
            .Where(mp => date >= mp.PlanStartDate && date <= mp.PlanEndDate)
            .OrderBy(mp => mp.PlanStartDate)
            .Select(mp => mp.Dishes
                .Where(d => !d.IsArchived && !d.RecipeItems.Any(r => r.Ingredient.IsArchived))
                .OrderBy(d => d.Category.Name)
                .ThenBy(d => d.Name)
                .Select(d => new DishListItemDto(
                    d.Id,
                    d.Name,
                    d.Weight,
                    d.Cost,
                    d.Category.Name,
                    d.DishUnit.Name))
                .ToList())
            .FirstOrDefaultAsync(cancellationToken);

        return plan ?? [];
    }

    private async Task<Result> ValidateDatesAsync(
        DateOnly startDate,
        DateOnly endDate,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (startDate > endDate)
        {
            errors.Add("Дата початку не повинна бути більшою ніж дата закінчення.");
        }

        var overlaps = await context.MenuPlans
            .AsNoTracking()
            .AnyAsync(mp => mp.Id != excludeId && mp.PlanStartDate <= endDate && mp.PlanEndDate >= startDate, cancellationToken);
        if (overlaps)
        {
            errors.Add("План меню перетинається з існуючими планами.");
        }

        return errors.Count == 0 ? Result.Ok() : Result.ValidationError(errors);
    }
}
