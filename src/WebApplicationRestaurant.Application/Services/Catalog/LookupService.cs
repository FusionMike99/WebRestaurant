using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Services.Catalog;

public interface ILookupService<TEntity> where TEntity : class, ILookupEntity, new()
{
    Task<PagedResult<LookupItemDto>> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LookupItemDto>> GetAllActiveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LookupItemDto>> GetAllActiveIncludingAsync(int? includeId, CancellationToken cancellationToken = default);
    Task<LookupEditDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(LookupEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(LookupEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> ArchiveOrDeleteAsync(int id, CancellationToken cancellationToken = default);
}

public sealed class LookupService<TEntity>(
    IApplicationDbContext context,
    ILogger<LookupService<TEntity>> logger) : ILookupService<TEntity>
    where TEntity : class, ILookupEntity, new()
{
    public async Task<PagedResult<LookupItemDto>> GetPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.Set<TEntity>()
            .AsNoTracking()
            .Where(x => !x.IsArchived)
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(x => new LookupItemDto(x.Id, x.Name))
            .ToListAsync(cancellationToken);

        return new PagedResult<LookupItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<IReadOnlyList<LookupItemDto>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        await context.Set<TEntity>()
            .AsNoTracking()
            .Where(x => !x.IsArchived)
            .OrderBy(x => x.Name)
            .Select(x => new LookupItemDto(x.Id, x.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<LookupItemDto>> GetAllActiveIncludingAsync(
        int? includeId,
        CancellationToken cancellationToken = default)
    {
        if (!includeId.HasValue || includeId.Value <= 0)
        {
            return await GetAllActiveAsync(cancellationToken);
        }

        var items = await context.Set<TEntity>()
            .AsNoTracking()
            .Where(x => !x.IsArchived || x.Id == includeId.Value)
            .OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.IsArchived })
            .ToListAsync(cancellationToken);

        return items
            .Select(x => new LookupItemDto(x.Id, x.IsArchived ? $"{x.Name} (архів)" : x.Name))
            .ToList();
    }

    public async Task<LookupEditDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        await context.Set<TEntity>()
            .AsNoTracking()
            .Where(x => x.Id == id && !x.IsArchived)
            .Select(x => new LookupEditDto { Id = x.Id, Version = x.Version, Name = x.Name })
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> CreateAsync(LookupEditDto dto, CancellationToken cancellationToken = default)
    {
        var name = dto.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<int>.ValidationError("Назва є обов'язковою.");
        }

        var normalizedName = name.ToLowerInvariant();
        var duplicateExists = await context.Set<TEntity>()
            .AsNoTracking()
            .AnyAsync(x => !x.IsArchived && x.NormalizedName == normalizedName, cancellationToken);
        if (duplicateExists)
        {
            return Result<int>.ValidationError($"Запис з назвою «{name}» вже існує.");
        }

        var entity = new TEntity { Name = name, IsArchived = false };
        context.Set<TEntity>().Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result<int>.ValidationError($"Запис з назвою «{name}» вже існує.");
        }

        logger.CatalogOperationCompleted(typeof(TEntity).Name, entity.Id, "created");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", typeof(TEntity).Name),
            new KeyValuePair<string, object?>("action", "created"));

        return Result<int>.Ok(entity.Id);
    }

    public async Task<Result> UpdateAsync(LookupEditDto dto, CancellationToken cancellationToken = default)
    {
        var name = dto.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.ValidationError("Назва є обов'язковою.");
        }

        var entity = await context.Set<TEntity>()
            .FirstOrDefaultAsync(x => x.Id == dto.Id && !x.IsArchived, cancellationToken);
        if (entity is null)
        {
            return Result.NotFound();
        }

        var normalizedName = name.ToLowerInvariant();
        var duplicateExists = await context.Set<TEntity>()
            .AsNoTracking()
            .AnyAsync(x => !x.IsArchived && x.Id != dto.Id && x.NormalizedName == normalizedName, cancellationToken);
        if (duplicateExists)
        {
            return Result.ValidationError($"Запис з назвою «{name}» вже існує.");
        }

        context.SetOriginalVersion(entity, dto.Version);
        entity.Name = name;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Запис був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.ValidationError($"Запис з назвою «{name}» вже існує.");
        }

        logger.CatalogOperationCompleted(typeof(TEntity).Name, entity.Id, "updated");
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", typeof(TEntity).Name),
            new KeyValuePair<string, object?>("action", "updated"));

        return Result.Ok();
    }

    public async Task<Result> ArchiveOrDeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await context.Set<TEntity>()
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsArchived, cancellationToken);
        if (entity is null)
        {
            return Result.NotFound();
        }

        var isReferenced = await IsReferencedAsync(id, cancellationToken);
        if (isReferenced)
        {
            entity.IsArchived = true;
        }
        else
        {
            context.Set<TEntity>().Remove(entity);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ClearChangeTracker();
            return Result.Conflict("Запис був змінений іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
        }
        catch (DbUpdateException ex) when (context.IsForeignKeyViolation(ex))
        {
            context.ClearChangeTracker();
            return Result.Conflict("Запис щойно був використаний іншим об'єктом. Оновіть сторінку та повторіть дію для архівації.");
        }

        var operation = isReferenced ? "archived" : "deleted";
        logger.CatalogOperationCompleted(typeof(TEntity).Name, id, operation);
        RestaurantTelemetry.CatalogEvents.Add(1,
            new KeyValuePair<string, object?>("entity", typeof(TEntity).Name),
            new KeyValuePair<string, object?>("action", operation));

        return Result.Ok();
    }

    private Task<bool> IsReferencedAsync(int id, CancellationToken cancellationToken)
    {
        if (typeof(TEntity) == typeof(Category))
        {
            return context.Dishes.AsNoTracking().AnyAsync(d => d.CategoryId == id, cancellationToken);
        }

        if (typeof(TEntity) == typeof(DishUnit))
        {
            return context.Dishes.AsNoTracking().AnyAsync(d => d.DishUnitId == id, cancellationToken);
        }

        if (typeof(TEntity) == typeof(IngredientUnit))
        {
            return context.Ingredients.AsNoTracking().AnyAsync(i => i.IngredientUnitId == id, cancellationToken);
        }

        throw new NotSupportedException($"Reference check is not implemented for {typeof(TEntity).Name}.");
    }
}
