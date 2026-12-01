using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;

namespace WebApplicationRestaurant.Application.Services.Ordering;

public interface ICartService
{
    IReadOnlyList<CartEntryDto> GetItems(string cartKey);
    Result AddOrIncrement(string cartKey, int itemId, decimal step = 1m);
    Result UpdateQuantity(string cartKey, int itemId, decimal newQuantity);
    void Remove(string cartKey, int itemId);
    void Clear(string cartKey);
}

public sealed class CartService(ISessionCartStore cartStore) : ICartService
{
    public const string CustomerOrderCartKey = "shoppingCart";
    public const string IngredientOrderCartKey = "ingredientsCart";

    public IReadOnlyList<CartEntryDto> GetItems(string cartKey) => cartStore.GetEntries(cartKey);

    public Result AddOrIncrement(string cartKey, int itemId, decimal step = 1m)
    {
        if (itemId <= 0 || step <= 0)
        {
            return Result.ValidationError("Некоректні параметри позиції кошика.");
        }

        var entries = cartStore.GetEntries(cartKey);
        var index = entries.FindIndex(e => e.ItemId == itemId);
        if (index >= 0)
        {
            entries[index] = entries[index] with { Quantity = entries[index].Quantity + step };
        }
        else
        {
            entries.Add(new CartEntryDto(itemId, step));
        }

        cartStore.SaveEntries(cartKey, entries);
        return Result.Ok();
    }

    public Result UpdateQuantity(string cartKey, int itemId, decimal newQuantity)
    {
        if (newQuantity <= 0)
        {
            return Result.ValidationError("Кількість має бути більшою за 0.");
        }

        var entries = cartStore.GetEntries(cartKey);
        var index = entries.FindIndex(e => e.ItemId == itemId);
        if (index < 0)
        {
            return Result.NotFound();
        }

        entries[index] = entries[index] with { Quantity = newQuantity };
        cartStore.SaveEntries(cartKey, entries);
        return Result.Ok();
    }

    public void Remove(string cartKey, int itemId)
    {
        var entries = cartStore.GetEntries(cartKey);
        entries.RemoveAll(e => e.ItemId == itemId);
        cartStore.SaveEntries(cartKey, entries);
    }

    public void Clear(string cartKey) => cartStore.Clear(cartKey);
}
