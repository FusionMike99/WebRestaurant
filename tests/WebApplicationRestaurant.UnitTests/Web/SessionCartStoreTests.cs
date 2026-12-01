using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Web.Session;

namespace WebApplicationRestaurant.UnitTests.Web;

public sealed class SessionCartStoreTests
{
    [Test]
    public async Task GetEntries_WhenHttpContextIsNull_ReturnsEmptyList()
    {
        var store = new SessionCartStore(new HttpContextAccessor { HttpContext = null });

        var entries = store.GetEntries(CartService.CustomerOrderCartKey);

        await Assert.That(entries).IsEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task GetEntries_WhenSessionKeyMissingOrWhitespace_ReturnsEmptyList(string? rawValue)
    {
        var session = new FakeSession();
        if (rawValue is not null)
        {
            session.SetString(CartService.CustomerOrderCartKey, rawValue);
        }

        var store = CreateStore(session);

        var entries = store.GetEntries(CartService.CustomerOrderCartKey);

        await Assert.That(entries).IsEmpty();
    }

    [Test]
    public async Task GetEntries_WhenSessionContainsJsonNull_ReturnsEmptyList()
    {
        var session = new FakeSession();
        session.SetString(CartService.CustomerOrderCartKey, "null");
        var store = CreateStore(session);

        var entries = store.GetEntries(CartService.CustomerOrderCartKey);

        await Assert.That(entries).IsEmpty();
    }

    [Test]
    public async Task GetEntries_WhenSessionContainsMalformedJson_ThrowsJsonException()
    {
        var session = new FakeSession();
        session.SetString(CartService.CustomerOrderCartKey, "{invalid-json");
        var store = CreateStore(session);

        await Assert.That(() => store.GetEntries(CartService.CustomerOrderCartKey))
            .Throws<JsonException>();
    }

    [Test]
    public async Task SaveEntriesAndGetEntries_ValidEntries_RoundTripsExactItemsAndWritesExpectedJson()
    {
        var session = new FakeSession();
        var store = CreateStore(session);
        CartEntryDto[] expected =
        [
            new(1, 2m),
            new(42, 3.75m)
        ];

        store.SaveEntries(CartService.IngredientOrderCartKey, expected);
        var rawJson = session.GetString(CartService.IngredientOrderCartKey);
        var loaded = store.GetEntries(CartService.IngredientOrderCartKey);

        using (Assert.Multiple())
        {
            await Assert.That(rawJson).IsEqualTo("[{\"ItemId\":1,\"Quantity\":2},{\"ItemId\":42,\"Quantity\":3.75}]");
            await Assert.That(loaded.ToArray()).IsEquivalentTo(expected, CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task SaveEntries_OverwritesPreviousEntriesAndSupportsEmptyCollection()
    {
        var session = new FakeSession();
        var store = CreateStore(session);
        store.SaveEntries(CartService.CustomerOrderCartKey, [new CartEntryDto(1, 5m)]);

        store.SaveEntries(CartService.CustomerOrderCartKey, []);

        using (Assert.Multiple())
        {
            await Assert.That(session.GetString(CartService.CustomerOrderCartKey)).IsEqualTo("[]");
            await Assert.That(store.GetEntries(CartService.CustomerOrderCartKey)).IsEmpty();
        }
    }

    [Test]
    public async Task SaveEntries_WhenHttpContextIsNull_DoesNotThrow()
    {
        var store = new SessionCartStore(new HttpContextAccessor { HttpContext = null });

        await Assert.That(() => store.SaveEntries(CartService.CustomerOrderCartKey, [new CartEntryDto(1, 1m)]))
            .ThrowsNothing();
    }

    [Test]
    public async Task SaveEntriesAndClear_IsolatesDifferentCartKeys()
    {
        var session = new FakeSession();
        var store = CreateStore(session);
        store.SaveEntries(CartService.CustomerOrderCartKey, [new CartEntryDto(10, 2m)]);
        store.SaveEntries(CartService.IngredientOrderCartKey, [new CartEntryDto(20, 4.5m)]);

        store.Clear(CartService.CustomerOrderCartKey);

        var remaining = await Assert.That(store.GetEntries(CartService.IngredientOrderCartKey)).HasSingleItem();
        using (Assert.Multiple())
        {
            await Assert.That(store.GetEntries(CartService.CustomerOrderCartKey)).IsEmpty();
            await Assert.That(remaining).IsEqualTo(new CartEntryDto(20, 4.5m));
        }
    }

    [Test]
    public async Task Clear_WhenHttpContextIsNullOrKeyMissing_DoesNotThrow()
    {
        var nullStore = new SessionCartStore(new HttpContextAccessor { HttpContext = null });
        var emptyStore = CreateStore(new FakeSession());

        using (Assert.Multiple())
        {
            await Assert.That(() => nullStore.Clear(CartService.CustomerOrderCartKey)).ThrowsNothing();
            await Assert.That(() => emptyStore.Clear("nonexistent-key")).ThrowsNothing();
        }
    }

    private static SessionCartStore CreateStore(ISession session)
    {
        var httpContext = new DefaultHttpContext { Session = session };
        return new SessionCartStore(new HttpContextAccessor { HttpContext = httpContext });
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
