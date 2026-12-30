using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Application.Services.Procurement;

public interface IIngredientOrderService
{
    Task<IReadOnlyList<IngredientCartItemViewDto>> GetCartViewAsync(CancellationToken cancellationToken = default);
    Task<Result> AddIngredientToCartAsync(int ingredientId, CancellationToken cancellationToken = default);
    Task<Result> UpdateCartItemQuantityAsync(int ingredientId, decimal newQuantity, CancellationToken cancellationToken = default);
    Task RemoveFromCartAsync(int ingredientId, CancellationToken cancellationToken = default);
    Task ClearCartAsync(CancellationToken cancellationToken = default);

    Task<Result<int>> CreateOrderAsync(DateOnly? orderDate, string cookerUserId, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateOrderAsync(DateOnly? orderDate, string cookerUserId, Guid? idempotencyKey, CancellationToken cancellationToken = default);
    Task<PagedResult<IngredientOrderListItemDto>> GetOrdersPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<IngredientOrderDetailsDto?> GetOrderDetailsAsync(int orderId, CancellationToken cancellationToken = default);
    Task<Result> CloseOrderAndReplenishStockAsync(int orderId, CancellationToken cancellationToken = default);
    Task<Result> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default);
}

public sealed class IngredientOrderService(
    IApplicationDbContext context,
    ICartService cartService,
    IRestaurantClock clock,
    ILogger<IngredientOrderService> logger) : IIngredientOrderService
{
    public const decimal MaxIngredientQuantity = 100_000m;

    public async Task<IReadOnlyList<IngredientCartItemViewDto>> GetCartViewAsync(CancellationToken cancellationToken = default)
    {
        var entries = await cartService.GetItemsAsync(CartService.IngredientOrderCartKey, cancellationToken);
        if (entries.Count == 0)
        {
            return [];
        }

        var ingredientIds = entries.Select(e => e.ItemId).Distinct().ToList();
        var ingredients = await context.Ingredients
            .AsNoTracking()
            .Where(i => !i.IsArchived && ingredientIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Name, UnitName = i.IngredientUnit.Name })
            .ToDictionaryAsync(i => i.Id, cancellationToken);

        return entries
            .Where(e => e.Quantity > 0 && e.Quantity <= MaxIngredientQuantity && ingredients.ContainsKey(e.ItemId))
            .Select(e =>
            {
                var ing = ingredients[e.ItemId];
                return new IngredientCartItemViewDto(ing.Id, ing.Name, ing.UnitName, e.Quantity);
            })
            .ToList();
    }

    public async Task<Result> AddIngredientToCartAsync(int ingredientId, CancellationToken cancellationToken = default)
    {
        var exists = await context.Ingredients
            .AsNoTracking()
            .AnyAsync(i => i.Id == ingredientId && !i.IsArchived, cancellationToken);
        if (!exists)
        {
            return Result.NotFound("Інгредієнт не знайдено.");
        }

        return await cartService.AddOrIncrementAsync(
            CartService.IngredientOrderCartKey,
            ingredientId,
            1m,
            MaxIngredientQuantity,
            cancellationToken);
    }

    public async Task<Result> UpdateCartItemQuantityAsync(int ingredientId, decimal newQuantity, CancellationToken cancellationToken = default)
    {
        if (!QuantityValidation.IsValidFractionalQuantity(newQuantity, MaxIngredientQuantity))
        {
            return Result.ValidationError($"Кількість інгредієнта має бути від {QuantityValidation.MinFractionalQuantity:0.###} до {MaxIngredientQuantity:0.###} (не більше 3 знаків після коми).");
        }

        return await cartService.UpdateQuantityAsync(
            CartService.IngredientOrderCartKey,
            ingredientId,
            newQuantity,
            MaxIngredientQuantity,
            cancellationToken);
    }

    public Task RemoveFromCartAsync(int ingredientId, CancellationToken cancellationToken = default) =>
        cartService.RemoveAsync(CartService.IngredientOrderCartKey, ingredientId, cancellationToken);

    public Task ClearCartAsync(CancellationToken cancellationToken = default) =>
        cartService.ClearAsync(CartService.IngredientOrderCartKey, cancellationToken);

    public Task<Result<int>> CreateOrderAsync(
        DateOnly? orderDate,
        string cookerUserId,
        CancellationToken cancellationToken = default) =>
        CreateOrderAsync(orderDate, cookerUserId, idempotencyKey: null, cancellationToken);

    public async Task<Result<int>> CreateOrderAsync(
        DateOnly? orderDate,
        string cookerUserId,
        Guid? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cookerUserId))
        {
            return Result<int>.Forbidden("Не вдалося визначити кухаря.");
        }

        if (idempotencyKey.HasValue)
        {
            var existingOrderId = await context.OrderIngredients
                .AsNoTracking()
                .Where(o => o.IdempotencyKey == idempotencyKey.Value && o.UserId == cookerUserId)
                .Select(o => (int?)o.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (existingOrderId.HasValue)
            {
                await TryClearCartAfterCommitAsync(existingOrderId.Value);
                return Result<int>.Ok(existingOrderId.Value);
            }
        }

        var entries = await cartService.GetItemsAsync(CartService.IngredientOrderCartKey, cancellationToken);

        using var activity = RestaurantTelemetry.ActivitySource.StartActivity("IngredientOrder.Create");
        activity?.SetTag("ingredient_order.items_count", entries.Count);

        if (!orderDate.HasValue)
        {
            return Result<int>.ValidationError("Дата замовлення є обов'язковою.");
        }

        var today = clock.Today;
        if (orderDate.Value < today.AddDays(-7) || orderDate.Value > today.AddYears(1))
        {
            return Result<int>.ValidationError("Дата замовлення має бути в межах від 7 днів тому до 1 року вперед.");
        }

        if (entries.Count == 0)
        {
            logger.IngredientOrderCreateValidationFailed(0, cookerUserId);
            return Result<int>.ValidationError("Кошик інгредієнтів порожній.");
        }

        var aggregatedEntries = new List<CartEntryDto>();
        foreach (var group in entries.GroupBy(e => e.ItemId))
        {
            decimal totalQty = 0m;
            foreach (var entry in group)
            {
                if (!QuantityValidation.IsValidFractionalQuantity(entry.Quantity, MaxIngredientQuantity))
                {
                    logger.IngredientOrderCreateValidationFailed(entries.Count, cookerUserId);
                    return Result<int>.ValidationError($"Кількість кожного інгредієнта має бути від {QuantityValidation.MinFractionalQuantity:0.###} до {MaxIngredientQuantity:0.###} (не більше 3 знаків після коми).");
                }

                totalQty += entry.Quantity;
            }

            if (totalQty > MaxIngredientQuantity)
            {
                logger.IngredientOrderCreateValidationFailed(entries.Count, cookerUserId);
                return Result<int>.ValidationError($"Кількість кожного інгредієнта має бути від {QuantityValidation.MinFractionalQuantity:0.###} до {MaxIngredientQuantity:0.###}.");
            }

            aggregatedEntries.Add(new CartEntryDto(group.Key, totalQty));
        }

        var ingredientIds = aggregatedEntries.Select(e => e.ItemId).ToList();
        var validIds = (await context.Ingredients
            .AsNoTracking()
            .Where(i => !i.IsArchived && ingredientIds.Contains(i.Id))
            .Select(i => i.Id)
            .ToListAsync(cancellationToken)).ToHashSet();

        if (validIds.Count != ingredientIds.Count)
        {
            logger.IngredientOrderCreateValidationFailed(aggregatedEntries.Count, cookerUserId);
            return Result<int>.ValidationError("Один або кілька інгредієнтів у кошику недоступні.");
        }

        var order = new OrderIngredients
        {
            CreateDate = clock.UtcNow,
            OrderDate = orderDate.Value,
            Status = IngredientOrderStatus.Open,
            UserId = cookerUserId,
            IdempotencyKey = idempotencyKey,
            Items = aggregatedEntries.Select(e => new OrderIngredientsItem
            {
                IngredientId = e.ItemId,
                Count = e.Quantity
            }).ToList()
        };

        context.OrderIngredients.Add(order);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (idempotencyKey.HasValue && context.IsUniqueOrExclusionViolation(ex))
        {
            context.ClearChangeTracker();
            var existingOrderId = await context.OrderIngredients
                .AsNoTracking()
                .Where(o => o.IdempotencyKey == idempotencyKey.Value && o.UserId == cookerUserId)
                .Select(o => (int?)o.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (existingOrderId.HasValue)
            {
                await TryClearCartAfterCommitAsync(existingOrderId.Value);
                return Result<int>.Ok(existingOrderId.Value);
            }

            throw;
        }
        catch (DbUpdateException)
        {
            context.ClearChangeTracker();
            throw;
        }

        await TryClearCartAfterCommitAsync(order.Id);

        activity?.SetTag("ingredient_order.id", order.Id);
        logger.IngredientOrderCreated(order.Id, order.Items.Count, order.UserId);
        RestaurantTelemetry.IngredientOrdersCreated.Add(1);

        return Result<int>.Ok(order.Id);
    }

    public async Task<PagedResult<IngredientOrderListItemDto>> GetOrdersPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.OrderIngredients
            .AsNoTracking()
            .OrderByDescending(o => o.CreateDate)
            .ThenByDescending(o => o.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(o => new IngredientOrderListItemDto(
                o.Id,
                o.CreateDate,
                o.OrderDate,
                o.Status,
                o.User.Name + " " + o.User.Surname,
                o.Items.Count))
            .ToListAsync(cancellationToken);

        return new PagedResult<IngredientOrderListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<IngredientOrderDetailsDto?> GetOrderDetailsAsync(
        int orderId,
        CancellationToken cancellationToken = default) =>
        await context.OrderIngredients
            .AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new IngredientOrderDetailsDto(
                o.Id,
                o.CreateDate,
                o.OrderDate,
                o.Status,
                o.User.Name + " " + o.User.Surname,
                o.Items
                    .OrderBy(i => i.Ingredient.Name)
                    .Select(i => new IngredientOrderItemDetailsDto(
                        i.IngredientId,
                        i.Ingredient.Name,
                        i.Ingredient.IngredientUnit.Name,
                        i.Count))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result> CloseOrderAndReplenishStockAsync(int orderId, CancellationToken cancellationToken = default)
    {
        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockIngredientOrderRowAsync(orderId, ct);

            var ingredientIds = await context.OrderIngredientsItems
                .AsNoTracking()
                .Where(i => i.OrderIngredientsId == orderId)
                .Select(i => i.IngredientId)
                .Distinct()
                .OrderBy(id => id)
                .ToListAsync(ct);

            if (ingredientIds.Count > 0)
            {
                await context.LockIngredientsAsync(ingredientIds, ct);
            }

            var order = await context.OrderIngredients
                .Include(o => o.Items)
                    .ThenInclude(i => i.Ingredient)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order is null)
            {
                logger.IngredientOrderNotFound(orderId);
                return Result.NotFound();
            }

            if (!order.TryClose())
            {
                return Result.ValidationError("Замовлення інгредієнтів вже закрито або скасовано.");
            }

            var archivedIngredients = order.Items
                .Where(i => i.Ingredient.IsArchived)
                .Select(i => i.Ingredient.Name)
                .ToList();
            if (archivedIngredients.Count > 0)
            {
                return Result.ValidationError(
                    $"Неможливо поповнити архівні інгредієнти: {string.Join(", ", archivedIngredients)}.");
            }

            var deliveryDate = clock.Today;
            foreach (var item in order.Items)
            {
                try
                {
                    item.Ingredient.Replenish(item.Count, deliveryDate);
                }
                catch (InvalidOperationException)
                {
                    return Result.ValidationError(
                        $"Залишок інгредієнта «{item.Ingredient.Name}» перевищує максимально допустиме значення ({Ingredient.MaxStockCount:0.###}).");
                }
            }

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ClearChangeTracker();
                return Result.Conflict("Дані замовлення або складу були змінені іншим користувачем.");
            }

            logger.IngredientOrderClosed(order.Id, order.Items.Count);
            RestaurantTelemetry.IngredientOrdersClosed.Add(1);
            return Result.Ok();
        }, cancellationToken);
    }

    public async Task<Result> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockIngredientOrderRowAsync(orderId, ct);

            var order = await context.OrderIngredients
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order is null)
            {
                logger.IngredientOrderNotFound(orderId);
                return Result.NotFound();
            }

            if (!order.TryCancel())
            {
                return Result.ValidationError("Замовлення інгредієнтів вже закрито або скасовано.");
            }

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ClearChangeTracker();
                return Result.Conflict("Дані замовлення були змінені іншим користувачем.");
            }

            logger.IngredientOrderCancelled(order.Id);
            RestaurantTelemetry.IngredientOrdersCancelled.Add(1);
            return Result.Ok();
        }, cancellationToken);
    }

    private async Task TryClearCartAfterCommitAsync(int orderId)
    {
        try
        {
            await cartService.ClearAsync(CartService.IngredientOrderCartKey, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.CartClearFailedAfterOrderCommit(CartService.IngredientOrderCartKey, orderId, ex);
        }
    }
}
