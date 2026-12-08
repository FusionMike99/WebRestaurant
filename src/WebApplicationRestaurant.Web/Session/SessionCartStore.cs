using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;

namespace WebApplicationRestaurant.Web.Session;

[JsonSerializable(typeof(List<CartEntryDto>))]
[JsonSerializable(typeof(IReadOnlyCollection<CartEntryDto>))]
internal partial class SessionCartJsonContext : JsonSerializerContext;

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
            return JsonSerializer.Deserialize(json, SessionCartJsonContext.Default.ListCartEntryDto) ?? [];
        }
        catch (JsonException ex)
        {
            logger.SessionCartCorrupted(cartKey, ex);
            session.Remove(scopedKey);
            await session.CommitAsync(cancellationToken);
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
        session.SetString(scopedKey, JsonSerializer.Serialize(entries, SessionCartJsonContext.Default.IReadOnlyCollectionCartEntryDto));
        await session.CommitAsync(cancellationToken);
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
        await session.CommitAsync(cancellationToken);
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
