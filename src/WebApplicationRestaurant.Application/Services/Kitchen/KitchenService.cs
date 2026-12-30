using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Application.Services.Kitchen;

public interface IKitchenService
{
    Task<PagedResult<KitchenDishItemDto>> GetPendingDishesAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<Result> TransitionDishStatusAsync(
        int orderId,
        int dishId,
        DishPreparationStatus targetStatus,
        string cookerUserId,
        CancellationToken cancellationToken = default);
}

public sealed class KitchenService(
    IApplicationDbContext context,
    ILogger<KitchenService> logger) : IKitchenService
{
    public async Task<PagedResult<KitchenDishItemDto>> GetPendingDishesAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.OrderItems
            .AsNoTracking()
            .Where(oi => oi.Status != DishPreparationStatus.Ready && oi.Order.Status == CustomerOrderStatus.Open)
            .OrderBy(oi => oi.Order.CreateTime)
            .ThenBy(oi => oi.OrderId)
            .ThenBy(oi => oi.DishId);

        var totalCount = await query.CountAsync(cancellationToken);
        var rawItems = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(oi => new
            {
                oi.OrderId,
                oi.DishId,
                DishName = oi.Dish.Name,
                TableNumber = oi.Order.Place.Number,
                oi.Count,
                oi.Status,
                CookerFullName = oi.Cooker == null ? null : oi.Cooker.Name + " " + oi.Cooker.Surname
            })
            .ToListAsync(cancellationToken);

        var items = rawItems
            .Select(oi => new KitchenDishItemDto(
                oi.OrderId,
                oi.DishId,
                oi.DishName,
                oi.TableNumber,
                oi.Count,
                oi.Status,
                DishPreparationStatusTransitions.NextStatus(oi.Status),
                oi.CookerFullName))
            .ToList();

        return new PagedResult<KitchenDishItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<Result> TransitionDishStatusAsync(
        int orderId,
        int dishId,
        DishPreparationStatus targetStatus,
        string cookerUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookerUserId))
        {
            return Result.Forbidden("Не вдалося визначити кухаря.");
        }

        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockOrderRowAsync(orderId, ct);

            var item = await context.OrderItems
                .Include(oi => oi.Order)
                .FirstOrDefaultAsync(oi => oi.OrderId == orderId && oi.DishId == dishId, ct);
            if (item is null)
            {
                logger.DishStatusItemNotFound(orderId, dishId);
                return Result.NotFound();
            }

            if (item.Order.Status != CustomerOrderStatus.Open)
            {
                return Result.ValidationError("Неможливо змінити статус страви у закритому або скасованому замовленні.");
            }

            var previousStatus = item.Status;
            if (!DishPreparationStatusTransitions.CanTransition(previousStatus, targetStatus))
            {
                logger.DishStatusTransitionRejected(orderId, dishId, previousStatus.ToString(), targetStatus.ToString());
                return Result.ValidationError($"Неприпустимий перехід статусу з «{previousStatus}» у «{targetStatus}».");
            }

            if (previousStatus == DishPreparationStatus.Accepted
                && !string.IsNullOrWhiteSpace(item.CookerUserId)
                && !string.Equals(item.CookerUserId, cookerUserId, StringComparison.Ordinal))
            {
                return Result.Forbidden("Страву вже готує інший кухар.");
            }

            if (targetStatus == DishPreparationStatus.Accepted)
            {
                var ingredientIds = await context.RecipeItems
                    .AsNoTracking()
                    .Where(r => r.DishId == item.DishId)
                    .Select(r => r.IngredientId)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToListAsync(ct);

                if (ingredientIds.Count > 0)
                {
                    await context.LockIngredientsAsync(ingredientIds, ct);
                }

                var recipeItems = await context.RecipeItems
                    .Include(r => r.Ingredient)
                    .Where(r => r.DishId == item.DishId)
                    .ToListAsync(ct);

                var archivedNames = new List<string>();
                var deficits = new List<string>();
                foreach (var recipeItem in recipeItems)
                {
                    if (recipeItem.Ingredient.IsArchived)
                    {
                        archivedNames.Add(recipeItem.Ingredient.Name);
                        continue;
                    }

                    var required = recipeItem.Quantity * item.Count;
                    if (recipeItem.Ingredient.Count < required)
                    {
                        deficits.Add($"{recipeItem.Ingredient.Name} (потрібно {required:0.###}, наявно {recipeItem.Ingredient.Count:0.###})");
                    }
                }

                if (archivedNames.Count > 0)
                {
                    return Result.ValidationError($"Неможливо прийняти страву: інгредієнти в архіві ({string.Join(", ", archivedNames)}).");
                }

                if (deficits.Count > 0)
                {
                    return Result.ValidationError($"Недостатньо інгредієнтів на складі: {string.Join(", ", deficits)}.");
                }

                foreach (var recipeItem in recipeItems)
                {
                    recipeItem.Ingredient.Consume(recipeItem.Quantity * item.Count);
                }
            }

            if (!item.TryTransitionStatus(targetStatus, cookerUserId))
            {
                logger.DishStatusTransitionRejected(orderId, dishId, previousStatus.ToString(), targetStatus.ToString());
                return Result.ValidationError($"Неприпустимий перехід статусу з «{previousStatus}» у «{targetStatus}».");
            }

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ClearChangeTracker();
                return Result.Conflict("Статус страви або залишки на складі вже були змінені іншим користувачем.");
            }

            logger.DishStatusChanged(item.OrderId, item.DishId, targetStatus.ToString(), cookerUserId);
            RestaurantTelemetry.DishStatusChanges.Add(1, new KeyValuePair<string, object?>("dish.status", targetStatus.ToString()));
            return Result.Ok();
        }, cancellationToken);
    }
}
