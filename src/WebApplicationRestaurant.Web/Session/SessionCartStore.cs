using System.Text.Json;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.DTOs;

namespace WebApplicationRestaurant.Web.Session;

public sealed class SessionCartStore(IHttpContextAccessor httpContextAccessor) : ISessionCartStore
{
    public List<CartEntryDto> GetEntries(string cartKey)
    {
        var session = httpContextAccessor.HttpContext?.Session;
        if (session is null)
        {
            return [];
        }

        var json = session.GetString(cartKey);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<CartEntryDto>>(json) ?? [];
    }

    public void SaveEntries(string cartKey, IReadOnlyCollection<CartEntryDto> entries)
    {
        var session = httpContextAccessor.HttpContext?.Session;
        if (session is null)
        {
            return;
        }

        session.SetString(cartKey, JsonSerializer.Serialize(entries));
    }

    public void Clear(string cartKey)
    {
        httpContextAccessor.HttpContext?.Session.Remove(cartKey);
    }
}
