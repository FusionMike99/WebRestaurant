using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using StackExchange.Redis;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Observability;

namespace WebApplicationRestaurant.Web.Session;

[JsonSerializable(typeof(List<CartEntryDto>))]
[JsonSerializable(typeof(IReadOnlyCollection<CartEntryDto>))]
internal partial class SessionCartJsonContext : JsonSerializerContext;

public sealed class SessionCartStore(
    IHttpContextAccessor httpContextAccessor,
    ILogger<SessionCartStore> logger,
    IConnectionMultiplexer? redis = null,
    IConfiguration? configuration = null) : ISessionCartStore
{
    private const int CartTtlSeconds = 30 * 60;

    private const string AddOrIncrementScript = """
        local key = KEYS[1]
        local field = ARGV[1]
        local step = tonumber(ARGV[2])
        local maxQty = tonumber(ARGV[3])
        local ttlSeconds = tonumber(ARGV[4])
        local raw = redis.call('HGET', key, field)
        local current = raw and tonumber(raw) or 0
        if current > maxQty - step then
            return -1
        end
        local updated = math.floor((current + step) * 1000 + 0.5) / 1000
        redis.call('HSET', key, field, string.format('%.3f', updated))
        redis.call('EXPIRE', key, ttlSeconds)
        return 1
        """;

    private const string UpdateQuantityScript = """
        local key = KEYS[1]
        local field = ARGV[1]
        local newQty = tonumber(ARGV[2])
        local ttlSeconds = tonumber(ARGV[3])
        if redis.call('HEXISTS', key, field) == 0 then
            return 0
        end
        redis.call('HSET', key, field, string.format('%.3f', newQty))
        redis.call('EXPIRE', key, ttlSeconds)
        return 1
        """;

    public async Task<List<CartEntryDto>> GetEntriesAsync(string cartKey, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId();
        if (userId is null)
        {
            return [];
        }

        if (TryGetRedisDb(out var db))
        {
            try
            {
                var redisKey = BuildRedisKey(userId, cartKey);
                var hashEntries = await db.HashGetAllAsync(redisKey);
                if (hashEntries.Length == 0)
                {
                    return [];
                }

                await db.KeyExpireAsync(redisKey, TimeSpan.FromSeconds(CartTtlSeconds));
                var result = new List<CartEntryDto>(hashEntries.Length);
                foreach (var entry in hashEntries)
                {
                    if (int.TryParse(entry.Name.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemId)
                        && decimal.TryParse(entry.Value.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var qty))
                    {
                        result.Add(new CartEntryDto(itemId, qty));
                    }
                    else
                    {
                        await db.HashDeleteAsync(redisKey, entry.Name);
                        logger.SessionCartCorrupted(cartKey, new FormatException("Malformed cart hash entry."));
                    }
                }

                result.Sort((a, b) => a.ItemId.CompareTo(b.ItemId));
                return result;
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis cart read failed for key {CartKey}; falling back to session.", cartKey);
            }
        }

        return await GetEntriesFromSessionAsync(userId, cartKey, cancellationToken);
    }

    public async Task SaveEntriesAsync(
        string cartKey,
        IReadOnlyCollection<CartEntryDto> entries,
        CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId();
        if (userId is null)
        {
            return;
        }

        if (TryGetRedisDb(out var db))
        {
            try
            {
                var redisKey = BuildRedisKey(userId, cartKey);
                var batch = db.CreateBatch();
                var deleteTask = batch.KeyDeleteAsync(redisKey);
                var hashFields = entries
                    .GroupBy(e => e.ItemId)
                    .Select(g => new HashEntry(
                        g.Key.ToString(CultureInfo.InvariantCulture),
                        g.Last().Quantity.ToString("0.###", CultureInfo.InvariantCulture)))
                    .ToArray();

                Task? setTask = null;
                Task? expireTask = null;
                if (hashFields.Length > 0)
                {
                    setTask = batch.HashSetAsync(redisKey, hashFields);
                    expireTask = batch.KeyExpireAsync(redisKey, TimeSpan.FromSeconds(CartTtlSeconds));
                }

                batch.Execute();
                await deleteTask;
                if (setTask is not null)
                {
                    await setTask;
                }

                if (expireTask is not null)
                {
                    await expireTask;
                }

                return;
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis cart save failed for key {CartKey}; falling back to session.", cartKey);
            }
        }

        await SaveEntriesToSessionAsync(userId, cartKey, entries, cancellationToken);
    }

    public async Task<Result> AddOrIncrementAsync(
        string cartKey,
        int itemId,
        decimal step,
        decimal maxQuantity,
        CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId();
        if (userId is null)
        {
            return Result.Ok();
        }

        if (TryGetRedisDb(out var db))
        {
            try
            {
                var redisKey = BuildRedisKey(userId, cartKey);
                var result = await db.ScriptEvaluateAsync(
                    AddOrIncrementScript,
                    [redisKey],
                    [
                        itemId.ToString(CultureInfo.InvariantCulture),
                        step.ToString("0.###", CultureInfo.InvariantCulture),
                        maxQuantity.ToString("0.###", CultureInfo.InvariantCulture),
                        CartTtlSeconds
                    ]);

                return (long)result == -1
                    ? Result.ValidationError($"Кількість позиції в кошику не може перевищувати {maxQuantity:0.###}.")
                    : Result.Ok();
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis atomic cart increment failed for key {CartKey}; falling back to session.", cartKey);
            }
        }

        var entries = await GetEntriesFromSessionAsync(userId, cartKey, cancellationToken);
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

        await SaveEntriesToSessionAsync(userId, cartKey, entries, cancellationToken);
        return Result.Ok();
    }

    public async Task<Result> UpdateQuantityAsync(
        string cartKey,
        int itemId,
        decimal newQuantity,
        decimal maxQuantity,
        CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId();
        if (userId is null)
        {
            return Result.NotFound();
        }

        if (TryGetRedisDb(out var db))
        {
            try
            {
                var redisKey = BuildRedisKey(userId, cartKey);
                var result = await db.ScriptEvaluateAsync(
                    UpdateQuantityScript,
                    [redisKey],
                    [
                        itemId.ToString(CultureInfo.InvariantCulture),
                        newQuantity.ToString("0.###", CultureInfo.InvariantCulture),
                        CartTtlSeconds
                    ]);

                return (long)result == 0 ? Result.NotFound() : Result.Ok();
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis atomic cart update failed for key {CartKey}; falling back to session.", cartKey);
            }
        }

        var entries = await GetEntriesFromSessionAsync(userId, cartKey, cancellationToken);
        var index = entries.FindIndex(e => e.ItemId == itemId);
        if (index < 0)
        {
            return Result.NotFound();
        }

        entries[index] = entries[index] with { Quantity = newQuantity };
        await SaveEntriesToSessionAsync(userId, cartKey, entries, cancellationToken);
        return Result.Ok();
    }

    public async Task RemoveItemAsync(string cartKey, int itemId, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId();
        if (userId is null)
        {
            return;
        }

        if (TryGetRedisDb(out var db))
        {
            try
            {
                var redisKey = BuildRedisKey(userId, cartKey);
                await db.HashDeleteAsync(redisKey, itemId.ToString(CultureInfo.InvariantCulture));
                return;
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis cart item removal failed for key {CartKey}; falling back to session.", cartKey);
            }
        }

        var entries = await GetEntriesFromSessionAsync(userId, cartKey, cancellationToken);
        entries.RemoveAll(e => e.ItemId == itemId);
        await SaveEntriesToSessionAsync(userId, cartKey, entries, cancellationToken);
    }

    public async Task ClearAsync(string cartKey, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId();
        if (userId is null)
        {
            return;
        }

        await ClearForUserAsync(userId, cartKey, cancellationToken);
    }

    public async Task ClearForUserAsync(string userId, string cartKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        if (TryGetRedisDb(out var db))
        {
            try
            {
                await db.KeyDeleteAsync(BuildRedisKey(userId, cartKey));
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Redis cart clear failed for key {CartKey}.", cartKey);
            }
        }

        var session = ResolveSession();
        if (session is not null)
        {
            await session.LoadAsync(cancellationToken);
            session.Remove($"{userId}:{cartKey}");
            await session.CommitAsync(cancellationToken);
        }
    }

    private async Task<List<CartEntryDto>> GetEntriesFromSessionAsync(
        string userId,
        string cartKey,
        CancellationToken cancellationToken)
    {
        var session = ResolveSession();
        if (session is null)
        {
            return [];
        }

        var scopedKey = $"{userId}:{cartKey}";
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

    private async Task SaveEntriesToSessionAsync(
        string userId,
        string cartKey,
        IReadOnlyCollection<CartEntryDto> entries,
        CancellationToken cancellationToken)
    {
        var session = ResolveSession();
        if (session is null)
        {
            return;
        }

        var scopedKey = $"{userId}:{cartKey}";
        await session.LoadAsync(cancellationToken);
        session.SetString(scopedKey, JsonSerializer.Serialize(entries, SessionCartJsonContext.Default.IReadOnlyCollectionCartEntryDto));
        await session.CommitAsync(cancellationToken);
    }

    private bool TryGetRedisDb(out IDatabase db)
    {
        if (redis is { IsConnected: true })
        {
            db = redis.GetDatabase();
            return true;
        }

        db = null!;
        return false;
    }

    private RedisKey BuildRedisKey(string userId, string cartKey)
    {
        var instanceName = configuration?["Cache:InstanceName"];
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            instanceName = "WebRestaurant:";
        }

        return $"{instanceName}cart:{userId}:{cartKey}";
    }

    private string? ResolveUserId()
    {
        var httpContext = httpContextAccessor.HttpContext;
        var userId = httpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }

    private ISession? ResolveSession()
    {
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            return null;
        }

        try
        {
            return httpContext.Session;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
