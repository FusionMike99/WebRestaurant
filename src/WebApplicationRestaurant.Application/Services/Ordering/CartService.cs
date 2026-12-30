using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;

namespace WebApplicationRestaurant.Application.Services.Ordering;

public interface ICartService
{
    Task<IReadOnlyList<CartEntryDto>> GetItemsAsync(string cartKey, CancellationToken cancellationToken = default);
    Task<Result> AddOrIncrementAsync(string cartKey, int itemId, decimal step = 1m, CancellationToken cancellationToken = default);
    Task<Result> AddOrIncrementAsync(string cartKey, int itemId, decimal step, decimal maxQuantity, CancellationToken cancellationToken = default);
    Task<Result> UpdateQuantityAsync(string cartKey, int itemId, decimal newQuantity, CancellationToken cancellationToken = default);
    Task<Result> UpdateQuantityAsync(string cartKey, int itemId, decimal newQuantity, decimal maxQuantity, CancellationToken cancellationToken = default);
    Task RemoveAsync(string cartKey, int itemId, CancellationToken cancellationToken = default);
    Task ClearAsync(string cartKey, CancellationToken cancellationToken = default);
}

public sealed class CartService(ISessionCartStore cartStore) : ICartService
{
    public const string CustomerOrderCartKey = "shoppingCart";
    public const string IngredientOrderCartKey = "ingredientsCart";
    public const decimal DefaultMaxQuantity = 100_000m;

    public async Task<IReadOnlyList<CartEntryDto>> GetItemsAsync(string cartKey, CancellationToken cancellationToken = default) =>
        await cartStore.GetEntriesAsync(cartKey, cancellationToken);

    public Task<Result> AddOrIncrementAsync(
        string cartKey,
        int itemId,
        decimal step = 1m,
        CancellationToken cancellationToken = default) =>
        AddOrIncrementAsync(cartKey, itemId, step, DefaultMaxQuantity, cancellationToken);

    public async Task<Result> AddOrIncrementAsync(
        string cartKey,
        int itemId,
        decimal step,
        decimal maxQuantity,
        CancellationToken cancellationToken = default)
    {
        if (itemId <= 0 || step <= 0 || maxQuantity <= 0 || step > maxQuantity || !QuantityValidation.HasValidPrecision(step, 3))
        {
            return Result.ValidationError("Некоректні параметри позиції кошика.");
        }

        return await cartStore.AddOrIncrementAsync(cartKey, itemId, step, maxQuantity, cancellationToken);
    }

    public Task<Result> UpdateQuantityAsync(
        string cartKey,
        int itemId,
        decimal newQuantity,
        CancellationToken cancellationToken = default) =>
        UpdateQuantityAsync(cartKey, itemId, newQuantity, DefaultMaxQuantity, cancellationToken);

    public async Task<Result> UpdateQuantityAsync(
        string cartKey,
        int itemId,
        decimal newQuantity,
        decimal maxQuantity,
        CancellationToken cancellationToken = default)
    {
        if (newQuantity <= 0)
        {
            return Result.ValidationError("Кількість має бути більшою за 0.");
        }

        if (maxQuantity <= 0 || newQuantity > maxQuantity)
        {
            return Result.ValidationError($"Кількість не може перевищувати {maxQuantity:0.###}.");
        }

        if (!QuantityValidation.IsValidFractionalQuantity(newQuantity, maxQuantity))
        {
            return Result.ValidationError($"Кількість має бути від {QuantityValidation.MinFractionalQuantity:0.###} до {maxQuantity:0.###} (не більше 3 знаків після коми).");
        }

        return await cartStore.UpdateQuantityAsync(cartKey, itemId, newQuantity, maxQuantity, cancellationToken);
    }

    public Task RemoveAsync(string cartKey, int itemId, CancellationToken cancellationToken = default) =>
        cartStore.RemoveItemAsync(cartKey, itemId, cancellationToken);

    public Task ClearAsync(string cartKey, CancellationToken cancellationToken = default) =>
        cartStore.ClearAsync(cartKey, cancellationToken);
}
