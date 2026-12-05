using System.Security.Claims;
using System.Text.Json;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;

namespace WebApplicationRestaurant.Web.Session;

public sealed class SessionCartStore(
    IHttpContextAccessor httpContextAccessor,
    ILogger<SessionCartStore> logger) : ISessionCartStore
{
    public async Task<List<CartEntryDto>> GetEntriesAsync(string cartKey, CancellationToken cancellationToken = default)
    {
        var (session, scopedKey) = ResolveSessionAndKey(cartKey);
        if (session is null || scopedKey is null)
        {
            return [];
        }

        await session.LoadAsync(cancellationToken);

        var json = session.GetString(scopedKey);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<CartEntryDto>>(json) ?? [];
        }
        catch (JsonException ex)
        {
            logger.SessionCartCorrupted(cartKey, ex);
            session.Remove(scopedKey);
            return [];
        }
    }

    public async Task SaveEntriesAsync(
        string cartKey,
        IReadOnlyCollection<CartEntryDto> entries,
        CancellationToken cancellationToken = default)
    {
        var (session, scopedKey) = ResolveSessionAndKey(cartKey);
        if (session is null || scopedKey is null)
        {
            return;
        }

        await session.LoadAsync(cancellationToken);
        session.SetString(scopedKey, JsonSerializer.Serialize(entries));
    }

    public async Task ClearAsync(string cartKey, CancellationToken cancellationToken = default)
    {
        var (session, scopedKey) = ResolveSessionAndKey(cartKey);
        if (session is null || scopedKey is null)
        {
            return;
        }

        await session.LoadAsync(cancellationToken);
        session.Remove(scopedKey);
    }

    private (ISession? Session, string? ScopedKey) ResolveSessionAndKey(string cartKey)
    {
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            return (null, null);
        }

        var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return (null, null);
        }

        ISession? session;
        try
        {
            session = httpContext.Session;
        }
        catch (InvalidOperationException)
        {
            return (null, null);
        }

        return (session, $"{userId}:{cartKey}");
    }
}
