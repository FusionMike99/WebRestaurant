using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Application.Services.Ordering;

public interface IOrderService
{
    Task<IReadOnlyList<OrderCartItemViewDto>> GetCartViewAsync(CancellationToken cancellationToken = default);
    Task<Result> AddDishToCartAsync(int dishId, CancellationToken cancellationToken = default);
    Task<Result> UpdateCartItemQuantityAsync(int dishId, int newQuantity, CancellationToken cancellationToken = default);
    Task RemoveFromCartAsync(int dishId, CancellationToken cancellationToken = default);
    Task ClearCartAsync(CancellationToken cancellationToken = default);

    Task<Result<int>> CreateOrderAsync(int placeId, string waiterUserId, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateOrderAsync(int placeId, string waiterUserId, Guid? idempotencyKey, CancellationToken cancellationToken = default);
    Task<PagedResult<OrderListItemDto>> GetWaiterOrdersAsync(string waiterUserId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<Result<OrderDetailsDto>> GetOrderDetailsForWaiterAsync(int orderId, string waiterUserId, CancellationToken cancellationToken = default);
    Task<Result> CloseOrderForWaiterAsync(int orderId, string waiterUserId, CancellationToken cancellationToken = default);
    Task<Result> CancelOrderForWaiterAsync(int orderId, string waiterUserId, CancellationToken cancellationToken = default);
}

public sealed class OrderService(
    IApplicationDbContext context,
    ICartService cartService,
    IRestaurantClock clock,
    ILogger<OrderService> logger) : IOrderService
{
    public const int MaxDishQuantity = 1000;
    private const decimal MaxOrderAmount = 999_999_999_999_999.99m;

    public async Task<IReadOnlyList<OrderCartItemViewDto>> GetCartViewAsync(CancellationToken cancellationToken = default)
    {
        var entries = await cartService.GetItemsAsync(CartService.CustomerOrderCartKey, cancellationToken);
        if (entries.Count == 0)
        {
            return [];
        }

        var dishIds = entries.Select(e => e.ItemId).Distinct().ToList();
        var dishes = await context.Dishes
            .AsNoTracking()
            .Where(d => !d.IsArchived && dishIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Name, d.Cost })
            .ToDictionaryAsync(d => d.Id, cancellationToken);

        var result = new List<OrderCartItemViewDto>();
        foreach (var entry in entries)
        {
            if (dishes.TryGetValue(entry.ItemId, out var dish)
                && entry.Quantity > 0
                && entry.Quantity <= MaxDishQuantity)
            {
                var qty = (int)Math.Truncate(entry.Quantity);
                if (qty > 0)
                {
                    result.Add(new OrderCartItemViewDto(
                        dish.Id,
                        dish.Name,
                        dish.Cost,
                        qty,
                        dish.Cost * qty));
                }
            }
        }

        return result;
    }

    public async Task<Result> AddDishToCartAsync(int dishId, CancellationToken cancellationToken = default)
    {
        var exists = await context.Dishes
            .AsNoTracking()
            .AnyAsync(d => d.Id == dishId && !d.IsArchived, cancellationToken);
        if (!exists)
        {
            return Result.NotFound("Страву не знайдено.");
        }

        var today = clock.Today;
        var inActiveMenu = await context.MenuPlans
            .AsNoTracking()
            .Where(mp => today >= mp.PlanStartDate && today <= mp.PlanEndDate)
            .AnyAsync(mp => mp.Dishes.Any(d => d.Id == dishId && !d.IsArchived), cancellationToken);
        if (!inActiveMenu)
        {
            return Result.ValidationError("Обрана страва відсутня в активному плані меню на сьогодні.");
        }

        return await cartService.AddOrIncrementAsync(CartService.CustomerOrderCartKey, dishId, 1m, MaxDishQuantity, cancellationToken);
    }

    public async Task<Result> UpdateCartItemQuantityAsync(int dishId, int newQuantity, CancellationToken cancellationToken = default)
    {
        if (newQuantity <= 0)
        {
            return Result.ValidationError("Кількість страв має бути більшою за 0.");
        }

        if (newQuantity > MaxDishQuantity)
        {
            return Result.ValidationError($"Кількість однієї страви не може перевищувати {MaxDishQuantity}.");
        }

        return await cartService.UpdateQuantityAsync(CartService.CustomerOrderCartKey, dishId, newQuantity, MaxDishQuantity, cancellationToken);
    }

    public Task RemoveFromCartAsync(int dishId, CancellationToken cancellationToken = default) =>
        cartService.RemoveAsync(CartService.CustomerOrderCartKey, dishId, cancellationToken);

    public Task ClearCartAsync(CancellationToken cancellationToken = default) =>
        cartService.ClearAsync(CartService.CustomerOrderCartKey, cancellationToken);

    public Task<Result<int>> CreateOrderAsync(
        int placeId,
        string waiterUserId,
        CancellationToken cancellationToken = default) =>
        CreateOrderAsync(placeId, waiterUserId, idempotencyKey: null, cancellationToken);

    public async Task<Result<int>> CreateOrderAsync(
        int placeId,
        string waiterUserId,
        Guid? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(waiterUserId))
        {
            return Result<int>.Forbidden("Не вдалося визначити офіціанта.");
        }

        if (idempotencyKey.HasValue)
        {
            var existingOrderId = await context.Orders
                .AsNoTracking()
                .Where(o => o.IdempotencyKey == idempotencyKey.Value && o.UserId == waiterUserId)
                .Select(o => (int?)o.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (existingOrderId.HasValue)
            {
                await cartService.ClearAsync(CartService.CustomerOrderCartKey, cancellationToken);
                return Result<int>.Ok(existingOrderId.Value);
            }
        }

        var cartItems = await cartService.GetItemsAsync(CartService.CustomerOrderCartKey, cancellationToken);

        using var activity = RestaurantTelemetry.ActivitySource.StartActivity("Order.Create");
        activity?.SetTag("order.place_id", placeId);
        activity?.SetTag("order.items_count", cartItems.Count);

        if (cartItems.Count == 0)
        {
            logger.OrderCreateValidationFailed(placeId, 0, waiterUserId);
            return Result<int>.ValidationError("Кошик порожній. Додайте хоча б одну страву перед оформленням замовлення.");
        }

        var placeExists = await context.Places
            .AsNoTracking()
            .AnyAsync(p => p.Id == placeId && !p.IsArchived, cancellationToken);
        if (!placeExists)
        {
            logger.OrderCreateValidationFailed(placeId, cartItems.Count, waiterUserId);
            return Result<int>.ValidationError("Обраний столик не існує.");
        }

        var today = clock.Today;
        var requestedDishIds = cartItems.Select(c => c.ItemId).Distinct().ToList();
        var dishPrices = await context.MenuPlans
            .AsNoTracking()
            .Where(mp => today >= mp.PlanStartDate && today <= mp.PlanEndDate)
            .SelectMany(mp => mp.Dishes)
            .Where(d => !d.IsArchived && requestedDishIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Cost })
            .Distinct()
            .ToDictionaryAsync(d => d.Id, d => d.Cost, cancellationToken);

        var orderItems = new List<OrderItem>();
        foreach (var entry in cartItems)
        {
            if (entry.Quantity <= 0 || entry.Quantity > MaxDishQuantity)
            {
                logger.OrderCreateValidationFailed(placeId, cartItems.Count, waiterUserId);
                return Result<int>.ValidationError($"Кількість кожної страви має бути від 1 до {MaxDishQuantity}.");
            }

            var qty = (int)Math.Truncate(entry.Quantity);
            if (qty <= 0)
            {
                logger.OrderCreateValidationFailed(placeId, cartItems.Count, waiterUserId);
                return Result<int>.ValidationError("Кількість кожної страви має бути більшою за 0.");
            }

            if (!dishPrices.TryGetValue(entry.ItemId, out var unitPrice))
            {
                logger.OrderCreateValidationFailed(placeId, cartItems.Count, waiterUserId);
                return Result<int>.ValidationError("Одна або кілька страв у кошику відсутні в активному меню на сьогодні.");
            }

            orderItems.Add(new OrderItem
            {
                DishId = entry.ItemId,
                Count = qty,
                UnitPrice = unitPrice,
                Status = DishPreparationStatus.Awaiting
            });
        }

        var order = new Order
        {
            CreateTime = clock.UtcNow,
            PlaceId = placeId,
            UserId = waiterUserId,
            IdempotencyKey = idempotencyKey,
            Status = CustomerOrderStatus.Open,
            Items = orderItems
        };
        order.RecalculateAmount();

        if (order.Amount > MaxOrderAmount)
        {
            logger.OrderCreateValidationFailed(placeId, cartItems.Count, waiterUserId);
            return Result<int>.ValidationError("Загальна сума замовлення перевищує допустимий ліміт.");
        }

        context.Orders.Add(order);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (idempotencyKey.HasValue && context.IsUniqueOrExclusionViolation(ex))
        {
            var existingOrderId = await context.Orders
                .AsNoTracking()
                .Where(o => o.IdempotencyKey == idempotencyKey.Value && o.UserId == waiterUserId)
                .Select(o => (int?)o.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (existingOrderId.HasValue)
            {
                await cartService.ClearAsync(CartService.CustomerOrderCartKey, cancellationToken);
                return Result<int>.Ok(existingOrderId.Value);
            }

            throw;
        }

        await cartService.ClearAsync(CartService.CustomerOrderCartKey, cancellationToken);

        activity?.SetTag("order.id", order.Id);
        logger.OrderCreated(order.Id, order.PlaceId, order.Items.Count, order.Amount, order.UserId);
        RestaurantTelemetry.OrdersCreated.Add(1);
        RestaurantTelemetry.OrderItemsCount.Record(order.Items.Count);

        return Result<int>.Ok(order.Id);
    }

    public async Task<PagedResult<OrderListItemDto>> GetWaiterOrdersAsync(
        string waiterUserId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, pageSize);
        var query = context.Orders
            .AsNoTracking()
            .Where(o => o.UserId == waiterUserId)
            .OrderByDescending(o => o.CreateTime)
            .ThenByDescending(o => o.Id);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .Select(o => new OrderListItemDto(
                o.Id,
                o.CreateTime,
                o.FinishTime,
                o.Amount,
                o.Status,
                o.Place.Number,
                o.User.Name + " " + o.User.Surname,
                o.Items.Count))
            .ToListAsync(cancellationToken);

        return new PagedResult<OrderListItemDto>(items, normalizedPage, normalizedSize, totalCount);
    }

    public async Task<Result<OrderDetailsDto>> GetOrderDetailsForWaiterAsync(
        int orderId,
        string waiterUserId,
        CancellationToken cancellationToken = default)
    {
        var order = await context.Orders
            .AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new
            {
                o.Id,
                o.UserId,
                o.CreateTime,
                o.FinishTime,
                o.Amount,
                o.Status,
                TableNumber = o.Place.Number,
                WaiterFullName = o.User.Name + " " + o.User.Surname,
                Items = o.Items
                    .OrderBy(i => i.Dish.Name)
                    .Select(i => new OrderItemDetailsDto(
                        i.DishId,
                        i.Dish.Name,
                        i.Count,
                        i.UnitPrice,
                        i.UnitPrice * i.Count,
                        i.Status,
                        i.Cooker == null ? null : i.Cooker.Name + " " + i.Cooker.Surname))
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null)
        {
            return Result<OrderDetailsDto>.NotFound();
        }

        if (!string.Equals(order.UserId, waiterUserId, StringComparison.Ordinal))
        {
            logger.OrderAccessForbidden(orderId, waiterUserId);
            return Result<OrderDetailsDto>.Forbidden("Ви не маєте доступу до чужого замовлення.");
        }

        return Result<OrderDetailsDto>.Ok(new OrderDetailsDto(
            order.Id,
            order.CreateTime,
            order.FinishTime,
            order.Amount,
            order.Status,
            order.TableNumber,
            order.WaiterFullName,
            order.Items));
    }

    public async Task<Result> CloseOrderForWaiterAsync(
        int orderId,
        string waiterUserId,
        CancellationToken cancellationToken = default)
    {
        using var activity = RestaurantTelemetry.ActivitySource.StartActivity("Order.Close");
        activity?.SetTag("order.id", orderId);

        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockOrderRowAsync(orderId, ct);

            var order = await context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order is null)
            {
                logger.OrderNotFound(orderId);
                return Result.NotFound();
            }

            if (!string.Equals(order.UserId, waiterUserId, StringComparison.Ordinal))
            {
                logger.OrderAccessForbidden(orderId, waiterUserId);
                return Result.Forbidden("Ви не можете закрити чуже замовлення.");
            }

            if (order.Status != CustomerOrderStatus.Open)
            {
                return Result.ValidationError("Замовлення вже закрито або скасовано.");
            }

            var unreadyCount = order.CountUnreadyItems();
            if (unreadyCount > 0)
            {
                logger.OrderCloseRejectedUnreadyDishes(order.Id, unreadyCount);
                return Result.ValidationError("Не приготовлені всі страви.");
            }

            if (!order.TryClose(clock.UtcNow))
            {
                return Result.ValidationError("Неможливо закрити замовлення.");
            }

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Conflict("Замовлення було змінено іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
            }

            logger.OrderClosed(order.Id, order.PlaceId);
            RestaurantTelemetry.OrdersClosed.Add(1);
            return Result.Ok();
        }, cancellationToken);
    }

    public async Task<Result> CancelOrderForWaiterAsync(
        int orderId,
        string waiterUserId,
        CancellationToken cancellationToken = default)
    {
        using var activity = RestaurantTelemetry.ActivitySource.StartActivity("Order.Cancel");
        activity?.SetTag("order.id", orderId);

        return await context.ExecuteInTransactionAsync(async ct =>
        {
            await context.LockOrderRowAsync(orderId, ct);

            var order = await context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order is null)
            {
                logger.OrderNotFound(orderId);
                return Result.NotFound();
            }

            if (!string.Equals(order.UserId, waiterUserId, StringComparison.Ordinal))
            {
                logger.OrderAccessForbidden(orderId, waiterUserId);
                return Result.Forbidden("Ви не можете скасувати чуже замовлення.");
            }

            if (order.Status != CustomerOrderStatus.Open)
            {
                return Result.ValidationError("Замовлення вже закрито або скасовано.");
            }

            if (!order.TryCancel(clock.UtcNow))
            {
                return Result.ValidationError("Неможливо скасувати замовлення: частина страв уже прийнята в роботу або готова.");
            }

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Conflict("Замовлення було змінено іншим користувачем. Оновіть сторінку та спробуйте ще раз.");
            }

            logger.OrderCancelled(order.Id, order.PlaceId, waiterUserId);
            RestaurantTelemetry.OrdersCancelled.Add(1);
            return Result.Ok();
        }, cancellationToken);
    }
}
