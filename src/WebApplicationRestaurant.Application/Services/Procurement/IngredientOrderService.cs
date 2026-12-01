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
    Result UpdateCartItemQuantity(int ingredientId, decimal newQuantity);
    void RemoveFromCart(int ingredientId);
    void ClearCart();

    Task<Result<int>> CreateOrderAsync(DateOnly orderDate, string cookerUserId, CancellationToken cancellationToken = default);
    Task<PagedResult<IngredientOrderListItemDto>> GetOrdersPageAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<IngredientOrderDetailsDto?> GetOrderDetailsAsync(int orderId, CancellationToken cancellationToken = default);
    Task<Result> CloseOrderAndReplenishStockAsync(int orderId, CancellationToken cancellationToken = default);
}

public sealed class IngredientOrderService(
    IApplicationDbContext context,
    ICartService cartService,
    TimeProvider timeProvider,
    ILogger<IngredientOrderService> logger) : IIngredientOrderService
{
    public async Task<IReadOnlyList<IngredientCartItemViewDto>> GetCartViewAsync(CancellationToken cancellationToken = default)
    {
        var entries = cartService.GetItems(CartService.IngredientOrderCartKey);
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
            .Where(e => e.Quantity > 0 && ingredients.ContainsKey(e.ItemId))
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

        return cartService.AddOrIncrement(CartService.IngredientOrderCartKey, ingredientId, 1m);
    }

    public Result UpdateCartItemQuantity(int ingredientId, decimal newQuantity)
    {
        if (newQuantity <= 0)
        {
            return Result.ValidationError("Кількість інгредієнта має бути більшою за 0.");
        }

        return cartService.UpdateQuantity(CartService.IngredientOrderCartKey, ingredientId, newQuantity);
    }

    public void RemoveFromCart(int ingredientId) =>
        cartService.Remove(CartService.IngredientOrderCartKey, ingredientId);

    public void ClearCart() =>
        cartService.Clear(CartService.IngredientOrderCartKey);

    public async Task<Result<int>> CreateOrderAsync(
        DateOnly orderDate,
        string cookerUserId,
        CancellationToken cancellationToken = default)
    {
        var entries = cartService.GetItems(CartService.IngredientOrderCartKey);

        using var activity = RestaurantTelemetry.ActivitySource.StartActivity("IngredientOrder.Create");
        activity?.SetTag("ingredient_order.items_count", entries.Count);

        if (string.IsNullOrWhiteSpace(cookerUserId))
        {
            return Result<int>.Forbidden("Не вдалося визначити кухаря.");
        }

        if (entries.Count == 0)
        {
            logger.IngredientOrderCreateValidationFailed(0, cookerUserId);
            return Result<int>.ValidationError("Кошик інгредієнтів порожній.");
        }

        if (entries.Any(e => e.Quantity <= 0))
        {
            logger.IngredientOrderCreateValidationFailed(entries.Count, cookerUserId);
            return Result<int>.ValidationError("Кількість кожного інгредієнта має бути більшою за 0.");
        }

        var ingredientIds = entries.Select(e => e.ItemId).Distinct().ToList();
        var validIds = (await context.Ingredients
            .AsNoTracking()
            .Where(i => !i.IsArchived && ingredientIds.Contains(i.Id))
            .Select(i => i.Id)
            .ToListAsync(cancellationToken)).ToHashSet();

        if (validIds.Count != ingredientIds.Count)
        {
            logger.IngredientOrderCreateValidationFailed(entries.Count, cookerUserId);
            return Result<int>.ValidationError("Один або кілька інгредієнтів у кошику недоступні.");
        }

        var order = new OrderIngredients
        {
            CreateDate = timeProvider.GetUtcNow(),
            OrderDate = orderDate,
            Status = IngredientOrderStatus.Open,
            UserId = cookerUserId,
            Items = entries.Select(e => new OrderIngredientsItem
            {
                IngredientId = e.ItemId,
                Count = e.Quantity
            }).ToList()
        };

        context.OrderIngredients.Add(order);
        await context.SaveChangesAsync(cancellationToken);

        cartService.Clear(CartService.IngredientOrderCartKey);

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
            .OrderByDescending(o => o.CreateDate);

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
            .AsSplitQuery()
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
                return Result.ValidationError("Замовлення інгредієнтів вже закрито.");
            }

            var deliveryDate = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            foreach (var item in order.Items)
            {
                item.Ingredient.Replenish(item.Count, deliveryDate);
            }

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Conflict("Дані замовлення або складу були змінені іншим користувачем.");
            }

            logger.IngredientOrderClosed(order.Id, order.Items.Count);
            RestaurantTelemetry.IngredientOrdersClosed.Add(1);
            return Result.Ok();
        }, cancellationToken);
    }
}
