using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Web.Session;

namespace WebApplicationRestaurant.UnitTests.Web;

public sealed class SessionCartStoreTests
{
    [Test]
    public async Task GetEntriesAsync_WhenHttpContextIsNull_ReturnsEmptyList()
    {
        var store = new SessionCartStore(new HttpContextAccessor { HttpContext = null }, NullLogger<SessionCartStore>.Instance);

        var entries = await store.GetEntriesAsync(CartService.CustomerOrderCartKey);

        await Assert.That(entries).IsEmpty();
    }

    [Test]
    public async Task GetEntriesAsync_WhenUserUnauthenticated_ReturnsEmptyList()
    {
        var session = new FakeSession();
        var httpContext = new DefaultHttpContext { Session = session };
        var store = new SessionCartStore(new HttpContextAccessor { HttpContext = httpContext }, NullLogger<SessionCartStore>.Instance);

        await store.SaveEntriesAsync(CartService.CustomerOrderCartKey, [new CartEntryDto(1, 2m)]);
        var entries = await store.GetEntriesAsync(CartService.CustomerOrderCartKey);

        await Assert.That(entries).IsEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task GetEntriesAsync_WhenSessionKeyMissingOrWhitespace_ReturnsEmptyList(string? rawValue)
    {
        var session = new FakeSession();
        if (rawValue is not null)
        {
            session.SetString($"user-1:{CartService.CustomerOrderCartKey}", rawValue);
        }

        var store = CreateStore(session, "user-1");

        var entries = await store.GetEntriesAsync(CartService.CustomerOrderCartKey);

        await Assert.That(entries).IsEmpty();
    }

    [Test]
    public async Task GetEntriesAsync_WhenSessionContainsMalformedJson_ClearsKeyAndReturnsEmptyList()
    {
        var session = new FakeSession();
        var scopedKey = $"user-1:{CartService.CustomerOrderCartKey}";
        session.SetString(scopedKey, "{invalid-json");
        var store = CreateStore(session, "user-1");

        var entries = await store.GetEntriesAsync(CartService.CustomerOrderCartKey);

        using (Assert.Multiple())
        {
            await Assert.That(entries).IsEmpty();
            await Assert.That(session.GetString(scopedKey)).IsNull();
        }
    }

    [Test]
    public async Task SaveEntriesAndGetEntriesAsync_IsolatesUsersOnSharedSession()
    {
        var sharedSession = new FakeSession();
        var waiterAStore = CreateStore(sharedSession, "waiter-a");
        var waiterBStore = CreateStore(sharedSession, "waiter-b");

        await waiterAStore.SaveEntriesAsync(CartService.CustomerOrderCartKey, [new CartEntryDto(10, 2m)]);

        var waiterAEntries = await waiterAStore.GetEntriesAsync(CartService.CustomerOrderCartKey);
        var waiterBEntries = await waiterBStore.GetEntriesAsync(CartService.CustomerOrderCartKey);

        var itemA = await Assert.That(waiterAEntries).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(itemA).IsEqualTo(new CartEntryDto(10, 2m));
            await Assert.That(waiterBEntries).IsEmpty();
        }
    }

    [Test]
    public async Task SaveEntriesAndClearAsync_IsolatesDifferentCartKeys()
    {
        var session = new FakeSession();
        var store = CreateStore(session, "user-1");
        await store.SaveEntriesAsync(CartService.CustomerOrderCartKey, [new CartEntryDto(10, 2m)]);
        await store.SaveEntriesAsync(CartService.IngredientOrderCartKey, [new CartEntryDto(20, 4.5m)]);

        await store.ClearAsync(CartService.CustomerOrderCartKey);

        var remaining = await Assert.That(await store.GetEntriesAsync(CartService.IngredientOrderCartKey)).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(await store.GetEntriesAsync(CartService.CustomerOrderCartKey)).IsEmpty();
            await Assert.That(remaining).IsEqualTo(new CartEntryDto(20, 4.5m));
        }
    }

    private static SessionCartStore CreateStore(ISession session, string userId)
    {
        var httpContext = new DefaultHttpContext
        {
            Session = session,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "TestAuth"))
        };
        return new SessionCartStore(new StubHttpContextAccessor(httpContext), NullLogger<SessionCartStore>.Instance);
    }

    private sealed class StubHttpContextAccessor(HttpContext? httpContext) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = httpContext;
    }

    private sealed class FakeSession : ISession
    {
        private readonly Dictionary<string, byte[]> _data = new(StringComparer.Ordinal);

        public bool IsAvailable => true;
        public string Id => "test-session-id";
        public IEnumerable<string> Keys => _data.Keys;

        public void Clear() => _data.Clear();
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Remove(string key) => _data.Remove(key);
        public void Set(string key, byte[] value) => _data[key] = value;

        public bool TryGetValue(string key, out byte[] value) => _data.TryGetValue(key, out value!);

        public void SetString(string key, string value) => Set(key, Encoding.UTF8.GetBytes(value));
        public string? GetString(string key) => TryGetValue(key, out var bytes) ? Encoding.UTF8.GetString(bytes) : null;
    }
}
