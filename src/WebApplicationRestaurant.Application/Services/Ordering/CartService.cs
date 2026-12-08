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
        if (itemId <= 0 || step <= 0 || maxQuantity <= 0 || step > maxQuantity)
        {
            return Result.ValidationError("Некоректні параметри позиції кошика.");
        }

        var entries = await cartStore.GetEntriesAsync(cartKey, cancellationToken);
        var index = entries.FindIndex(e => e.ItemId == itemId);
        if (index >= 0)
        {
            if (entries[index].Quantity > maxQuantity - step)
            {
                return Result.ValidationError($"Кількість позиції в кошику не може перевищувати {maxQuantity:0.###}.");
            }

            entries[index] = entries[index] with { Quantity = entries[index].Quantity + step };
        }
        else
        {
            entries.Add(new CartEntryDto(itemId, step));
        }

        await cartStore.SaveEntriesAsync(cartKey, entries, cancellationToken);
        return Result.Ok();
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

        var entries = await cartStore.GetEntriesAsync(cartKey, cancellationToken);
        var index = entries.FindIndex(e => e.ItemId == itemId);
        if (index < 0)
        {
            return Result.NotFound();
        }

        entries[index] = entries[index] with { Quantity = newQuantity };
        await cartStore.SaveEntriesAsync(cartKey, entries, cancellationToken);
        return Result.Ok();
    }

    public async Task RemoveAsync(string cartKey, int itemId, CancellationToken cancellationToken = default)
    {
        var entries = await cartStore.GetEntriesAsync(cartKey, cancellationToken);
        entries.RemoveAll(e => e.ItemId == itemId);
        await cartStore.SaveEntriesAsync(cartKey, entries, cancellationToken);
    }

    public Task ClearAsync(string cartKey, CancellationToken cancellationToken = default) =>
        cartStore.ClearAsync(cartKey, cancellationToken);
}
