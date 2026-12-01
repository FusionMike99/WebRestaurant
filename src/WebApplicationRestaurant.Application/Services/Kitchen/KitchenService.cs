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

        var item = await context.OrderItems
            .FirstOrDefaultAsync(oi => oi.OrderId == orderId && oi.DishId == dishId, cancellationToken);
        if (item is null)
        {
            logger.DishStatusItemNotFound(orderId, dishId);
            return Result.NotFound();
        }

        var previousStatus = item.Status;
        if (!item.TryTransitionStatus(targetStatus, cookerUserId))
        {
            logger.DishStatusTransitionRejected(orderId, dishId, previousStatus.ToString(), targetStatus.ToString());
            return Result.ValidationError($"Неприпустимий перехід статусу з «{previousStatus}» у «{targetStatus}».");
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Conflict("Статус страви вже був змінений іншим кухарем.");
        }

        logger.DishStatusChanged(item.OrderId, item.DishId, targetStatus.ToString(), cookerUserId);
        RestaurantTelemetry.DishStatusChanges.Add(1, new KeyValuePair<string, object?>("dish.status", targetStatus.ToString()));
        return Result.Ok();
    }
}
