using Microsoft.Extensions.Logging;

namespace WebApplicationRestaurant.Application.Observability;

public static partial class LogEvents
{
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "Database initialization and seeding completed.")]
    public static partial void DatabaseSeedCompleted(this ILogger logger);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Error,
        Message = "An error occurred while seeding the database.")]
    public static partial void DatabaseSeedFailed(this ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Error,
        Message = "Unhandled exception processing request at {Path} (RequestId: {RequestId}).")]
    public static partial void UnhandledException(this ILogger logger, Exception exception, string path, string requestId);

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Information,
        Message = "User {UserId} logged in successfully.")]
    public static partial void UserLoginSucceeded(this ILogger logger, string userId);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Warning,
        Message = "Failed login attempt (LockedOut: {IsLockedOut}, NotAllowed: {IsNotAllowed}).")]
    public static partial void UserLoginFailed(this ILogger logger, bool isLockedOut, bool isNotAllowed);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Information,
        Message = "User {UserId} logged out.")]
    public static partial void UserLoggedOut(this ILogger logger, string userId);

    [LoggerMessage(
        EventId = 2004,
        Level = LogLevel.Warning,
        Message = "Login rate limit exceeded ({LimiterBackend}).")]
    public static partial void LoginRateLimited(this ILogger logger, string limiterBackend);

    [LoggerMessage(
        EventId = 7001,
        Level = LogLevel.Warning,
        Message = "OpenTelemetry OTLP endpoint configuration is invalid; OTLP exporter was not enabled.")]
    public static partial void InvalidOtlpEndpointConfigured(this ILogger logger);

    [LoggerMessage(
        EventId = 2010,
        Level = LogLevel.Information,
        Message = "Created user {TargetUserId}.")]
    public static partial void UserCreated(this ILogger logger, string targetUserId);

    [LoggerMessage(
        EventId = 2011,
        Level = LogLevel.Warning,
        Message = "Failed to create user (Codes: {ErrorCodes}).")]
    public static partial void UserCreateFailed(this ILogger logger, string errorCodes);

    [LoggerMessage(
        EventId = 2012,
        Level = LogLevel.Information,
        Message = "Updated user {TargetUserId}.")]
    public static partial void UserUpdated(this ILogger logger, string targetUserId);

    [LoggerMessage(
        EventId = 2013,
        Level = LogLevel.Warning,
        Message = "Failed to update user {TargetUserId} (Codes: {ErrorCodes}).")]
    public static partial void UserUpdateFailed(this ILogger logger, string targetUserId, string errorCodes);

    [LoggerMessage(
        EventId = 2014,
        Level = LogLevel.Information,
        Message = "Deleted user {TargetUserId}.")]
    public static partial void UserDeleted(this ILogger logger, string targetUserId);

    [LoggerMessage(
        EventId = 2015,
        Level = LogLevel.Warning,
        Message = "Failed to delete user {TargetUserId} (Codes: {ErrorCodes}).")]
    public static partial void UserDeleteFailed(this ILogger logger, string targetUserId, string errorCodes);

    [LoggerMessage(
        EventId = 2016,
        Level = LogLevel.Information,
        Message = "Reset password for user {TargetUserId}.")]
    public static partial void UserPasswordChanged(this ILogger logger, string targetUserId);

    [LoggerMessage(
        EventId = 2017,
        Level = LogLevel.Warning,
        Message = "Failed to reset password for user {TargetUserId} (Codes: {ErrorCodes}).")]
    public static partial void UserPasswordChangeFailed(this ILogger logger, string targetUserId, string errorCodes);

    [LoggerMessage(
        EventId = 2020,
        Level = LogLevel.Information,
        Message = "Created role {RoleName}.")]
    public static partial void RoleCreated(this ILogger logger, string roleName);

    [LoggerMessage(
        EventId = 2021,
        Level = LogLevel.Warning,
        Message = "Failed to create role {RoleName} (Codes: {ErrorCodes}).")]
    public static partial void RoleCreateFailed(this ILogger logger, string roleName, string errorCodes);

    [LoggerMessage(
        EventId = 2022,
        Level = LogLevel.Information,
        Message = "Deleted role {RoleId} ({RoleName}).")]
    public static partial void RoleDeleted(this ILogger logger, string roleId, string roleName);

    [LoggerMessage(
        EventId = 2023,
        Level = LogLevel.Information,
        Message = "Updated roles for user {TargetUserId} (Added: [{AddedRoles}], Removed: [{RemovedRoles}]).")]
    public static partial void UserRolesUpdated(this ILogger logger, string targetUserId, string addedRoles, string removedRoles);

    [LoggerMessage(
        EventId = 3001,
        Level = LogLevel.Information,
        Message = "Created customer order {OrderId} for place {PlaceId} with {ItemsCount} items (Amount: {Amount}) by waiter {WaiterUserId}.")]
    public static partial void OrderCreated(this ILogger logger, int orderId, int placeId, int itemsCount, decimal amount, string waiterUserId);

    [LoggerMessage(
        EventId = 3002,
        Level = LogLevel.Warning,
        Message = "Validation failed when creating customer order for place {PlaceId} with {ItemsCount} items by waiter {WaiterUserId}.")]
    public static partial void OrderCreateValidationFailed(this ILogger logger, int placeId, int itemsCount, string waiterUserId);

    [LoggerMessage(
        EventId = 3003,
        Level = LogLevel.Information,
        Message = "Closed customer order {OrderId} for place {PlaceId}.")]
    public static partial void OrderClosed(this ILogger logger, int orderId, int placeId);

    [LoggerMessage(
        EventId = 3004,
        Level = LogLevel.Warning,
        Message = "Rejected closing customer order {OrderId}: {UnreadyCount} dishes are not ready.")]
    public static partial void OrderCloseRejectedUnreadyDishes(this ILogger logger, int orderId, int unreadyCount);

    [LoggerMessage(
        EventId = 3005,
        Level = LogLevel.Warning,
        Message = "Customer order {OrderId} was not found.")]
    public static partial void OrderNotFound(this ILogger logger, int orderId);

    [LoggerMessage(
        EventId = 3006,
        Level = LogLevel.Warning,
        Message = "Forbidden order access for order {OrderId} by waiter {WaiterUserId}.")]
    public static partial void OrderAccessForbidden(this ILogger logger, int orderId, string waiterUserId);

    [LoggerMessage(
        EventId = 3010,
        Level = LogLevel.Information,
        Message = "Changed dish {DishId} status to {Status} in order {OrderId} by cooker {CookerUserId}.")]
    public static partial void DishStatusChanged(this ILogger logger, int orderId, int dishId, string status, string cookerUserId);

    [LoggerMessage(
        EventId = 3011,
        Level = LogLevel.Warning,
        Message = "Order item not found when changing dish status (OrderId: {OrderId}, DishId: {DishId}).")]
    public static partial void DishStatusItemNotFound(this ILogger logger, int orderId, int dishId);

    [LoggerMessage(
        EventId = 3012,
        Level = LogLevel.Warning,
        Message = "Rejected invalid dish status transition from {FromStatus} to {ToStatus} (OrderId: {OrderId}, DishId: {DishId}).")]
    public static partial void DishStatusTransitionRejected(this ILogger logger, int orderId, int dishId, string fromStatus, string toStatus);

    [LoggerMessage(
        EventId = 4001,
        Level = LogLevel.Information,
        Message = "Created reservation {ReservationId} for table {TableNumber} (PlaceId: {PlaceId}, ReserveTime: {ReserveTime}, ActorUserId: {ActorUserId}).")]
    public static partial void TableBooked(this ILogger logger, int reservationId, int placeId, int tableNumber, DateTimeOffset reserveTime, string actorUserId);

    [LoggerMessage(
        EventId = 4002,
        Level = LogLevel.Information,
        Message = "Cancelled reservation {ReservationId} for table {TableNumber} (PlaceId: {PlaceId}, ActorUserId: {ActorUserId}).")]
    public static partial void TableUnbooked(this ILogger logger, int reservationId, int placeId, int tableNumber, string actorUserId);

    [LoggerMessage(
        EventId = 5001,
        Level = LogLevel.Information,
        Message = "Created ingredient order {OrderId} with {ItemsCount} items by user {CookerUserId}.")]
    public static partial void IngredientOrderCreated(this ILogger logger, int orderId, int itemsCount, string cookerUserId);

    [LoggerMessage(
        EventId = 5002,
        Level = LogLevel.Warning,
        Message = "Validation failed when creating ingredient order with {ItemsCount} items by user {CookerUserId}.")]
    public static partial void IngredientOrderCreateValidationFailed(this ILogger logger, int itemsCount, string cookerUserId);

    [LoggerMessage(
        EventId = 5003,
        Level = LogLevel.Information,
        Message = "Closed ingredient order {OrderId} and replenished {ItemsCount} ingredients.")]
    public static partial void IngredientOrderClosed(this ILogger logger, int orderId, int itemsCount);

    [LoggerMessage(
        EventId = 5004,
        Level = LogLevel.Warning,
        Message = "Ingredient order {OrderId} was not found.")]
    public static partial void IngredientOrderNotFound(this ILogger logger, int orderId);

    [LoggerMessage(
        EventId = 5005,
        Level = LogLevel.Information,
        Message = "Cancelled ingredient order {OrderId}.")]
    public static partial void IngredientOrderCancelled(this ILogger logger, int orderId);

    [LoggerMessage(
        EventId = 6001,
        Level = LogLevel.Information,
        Message = "Catalog entity {EntityType} ({EntityId}) operation {Operation} completed.")]
    public static partial void CatalogOperationCompleted(this ILogger logger, string entityType, int entityId, string operation);

    [LoggerMessage(
        EventId = 6002,
        Level = LogLevel.Warning,
        Message = "Corrupted session cart payload for key {CartKey}; resetting cart.")]
    public static partial void SessionCartCorrupted(this ILogger logger, string cartKey, Exception exception);

    [LoggerMessage(
        EventId = 6003,
        Level = LogLevel.Warning,
        Message = "Failed to clear cart {CartKey} after committing order {OrderId}.")]
    public static partial void CartClearFailedAfterOrderCommit(this ILogger logger, string cartKey, int orderId, Exception exception);

    [LoggerMessage(
        EventId = 2018,
        Level = LogLevel.Information,
        Message = "Unlocked user {TargetUserId}.")]
    public static partial void UserUnlocked(this ILogger logger, string targetUserId);

    [LoggerMessage(
        EventId = 2019,
        Level = LogLevel.Information,
        Message = "Deactivated user {TargetUserId} by actor {ActorUserId}.")]
    public static partial void UserDeactivated(this ILogger logger, string targetUserId, string actorUserId);

    [LoggerMessage(
        EventId = 2024,
        Level = LogLevel.Information,
        Message = "Activated user {TargetUserId}.")]
    public static partial void UserActivated(this ILogger logger, string targetUserId);

    [LoggerMessage(
        EventId = 3007,
        Level = LogLevel.Information,
        Message = "Cancelled customer order {OrderId} for place {PlaceId} by waiter {WaiterUserId}.")]
    public static partial void OrderCancelled(this ILogger logger, int orderId, int placeId, string waiterUserId);

    [LoggerMessage(
        EventId = 3008,
        Level = LogLevel.Information,
        Message = "Reassigned customer order {OrderId} from waiter {FromWaiterUserId} to {ToWaiterUserId} by actor {ActorUserId}.")]
    public static partial void OrderReassigned(this ILogger logger, int orderId, string fromWaiterUserId, string toWaiterUserId, string actorUserId);

    [LoggerMessage(
        EventId = 3009,
        Level = LogLevel.Information,
        Message = "Closed customer order {OrderId} for place {PlaceId} by admin {AdminUserId}.")]
    public static partial void OrderClosedByAdmin(this ILogger logger, int orderId, int placeId, string adminUserId);

    [LoggerMessage(
        EventId = 3013,
        Level = LogLevel.Information,
        Message = "Cancelled customer order {OrderId} for place {PlaceId} by admin {AdminUserId}.")]
    public static partial void OrderCancelledByAdmin(this ILogger logger, int orderId, int placeId, string adminUserId);
}
