using Microsoft.EntityFrameworkCore;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application.Abstractions;

public interface IApplicationDbContext
{
    DbSet<Category> Categories { get; }
    DbSet<Dish> Dishes { get; }
    DbSet<DishUnit> DishUnits { get; }
    DbSet<Ingredient> Ingredients { get; }
    DbSet<IngredientUnit> IngredientUnits { get; }
    DbSet<RecipeItem> RecipeItems { get; }
    DbSet<MenuPlan> MenuPlans { get; }
    DbSet<Order> Orders { get; }
    DbSet<OrderItem> OrderItems { get; }
    DbSet<OrderIngredients> OrderIngredients { get; }
    DbSet<OrderIngredientsItem> OrderIngredientsItems { get; }
    DbSet<Place> Places { get; }
    DbSet<Reservation> Reservations { get; }
    DbSet<Schedule> Schedules { get; }

    DbSet<TEntity> Set<TEntity>() where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default);

    void SetOriginalVersion<TEntity>(TEntity entity, uint version) where TEntity : class;

    bool IsUniqueOrExclusionViolation(DbUpdateException exception);

    bool IsForeignKeyViolation(DbUpdateException exception);

    Task LockOrderRowAsync(int orderId, CancellationToken cancellationToken = default);

    Task LockIngredientOrderRowAsync(int orderId, CancellationToken cancellationToken = default);

    Task LockIngredientsAsync(IReadOnlyCollection<int> ingredientIds, CancellationToken cancellationToken = default);

    Task LockRoleRowAsync(string normalizedRoleName, CancellationToken cancellationToken = default);

    void ClearChangeTracker();
}

public interface ISessionCartStore
{
    Task<List<CartEntryDto>> GetEntriesAsync(string cartKey, CancellationToken cancellationToken = default);
    Task SaveEntriesAsync(string cartKey, IReadOnlyCollection<CartEntryDto> entries, CancellationToken cancellationToken = default);
    Task<Result> AddOrIncrementAsync(string cartKey, int itemId, decimal step, decimal maxQuantity, CancellationToken cancellationToken = default);
    Task<Result> UpdateQuantityAsync(string cartKey, int itemId, decimal newQuantity, decimal maxQuantity, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken = default);
    Task ClearAsync(string cartKey, CancellationToken cancellationToken = default);
    Task ClearForUserAsync(string userId, string cartKey, CancellationToken cancellationToken = default);
}

public interface IUserManagementService
{
    Task<PagedResult<UserListItemDto>> GetUsersAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<UserEditDto?> GetUserForEditAsync(string id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WaiterOptionDto>> GetWaitersAsync(CancellationToken cancellationToken = default);
    Task<bool> IsWaiterAsync(string userId, CancellationToken cancellationToken = default);
    Task<Result<string>> CreateUserAsync(CreateUserDto dto, CancellationToken cancellationToken = default);
    Task<Result> UpdateUserAsync(UserEditDto dto, CancellationToken cancellationToken = default);
    Task<Result> DeleteUserAsync(string id, string? actorUserId = null, CancellationToken cancellationToken = default);
    Task<Result> DeactivateUserAsync(string id, string? actorUserId = null, CancellationToken cancellationToken = default);
    Task<Result> ActivateUserAsync(string id, CancellationToken cancellationToken = default);
    Task<Result> ResetPasswordAsync(AdminResetPasswordDto dto, CancellationToken cancellationToken = default);
    Task<Result> UnlockUserAsync(string id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RoleListItemDto>> GetRolesAsync(CancellationToken cancellationToken = default);
    Task<Result> CreateRoleAsync(string roleName, CancellationToken cancellationToken = default);
    Task<Result> DeleteRoleAsync(string roleId, CancellationToken cancellationToken = default);
    Task<UserRolesEditDto?> GetUserRolesAsync(string userId, CancellationToken cancellationToken = default);
    Task<Result> UpdateUserRolesAsync(string userId, IReadOnlyCollection<string> roles, string? actorUserId = null, CancellationToken cancellationToken = default, string? concurrencyStamp = null);
}
