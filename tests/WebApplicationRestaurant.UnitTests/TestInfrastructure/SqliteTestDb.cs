using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using WebApplicationRestaurant.Application.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Infrastructure.Data;

namespace WebApplicationRestaurant.UnitTests.TestInfrastructure;

public sealed class SqliteTestDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ConcurrencyFailureInterceptor _concurrencyInterceptor = new();
    public ApplicationContext Context { get; }

    public SqliteTestDb()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _connection.CreateFunction("lower", (string? value) => value?.ToLowerInvariant());

        var options = new DbContextOptionsBuilder<ApplicationContext>()
            .UseSqlite(_connection)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(_concurrencyInterceptor)
            .Options;

        Context = new ApplicationContext(options);
        Context.Database.EnsureCreated();
    }

    public void FailNextSaveWithConcurrencyException() => _concurrencyInterceptor.Arm();

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private sealed class ConcurrencyFailureInterceptor : SaveChangesInterceptor
    {
        private int _failNextSave;

        public void Arm() => Interlocked.Exchange(ref _failNextSave, 1);

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result)
        {
            ThrowIfArmed();
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            ThrowIfArmed();
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private void ThrowIfArmed()
        {
            if (Interlocked.Exchange(ref _failNextSave, 0) == 1)
            {
                throw new DbUpdateConcurrencyException("Simulated concurrency conflict.");
            }
        }
    }
}

public sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

public sealed class FakeRestaurantClock : IRestaurantClock
{
    private readonly FakeTimeProvider _timeProvider;
    private readonly RestaurantClock _inner;

    public FakeRestaurantClock(DateTimeOffset utcNow, string? timeZoneId = "UTC")
    {
        _timeProvider = new FakeTimeProvider(utcNow);
        _inner = new RestaurantClock(_timeProvider, timeZoneId ?? "UTC");
    }

    public DateTimeOffset UtcNow => _inner.UtcNow;
    public DateTimeOffset LocalNow => _inner.LocalNow;
    public DateOnly Today => _inner.Today;
    public TimeZoneInfo TimeZone => _inner.TimeZone;

    public DateTimeOffset ToRestaurantTime(DateTimeOffset utcTime) => _inner.ToRestaurantTime(utcTime);
    public DateTimeOffset ToUtc(DateTime localTime) => _inner.ToUtc(localTime);
    public void Advance(TimeSpan delta) => _timeProvider.Advance(delta);
}

public sealed class InMemoryCartStore : ISessionCartStore
{
    private readonly Dictionary<string, List<CartEntryDto>> _store = new(StringComparer.Ordinal);

    public Task<List<CartEntryDto>> GetEntriesAsync(string cartKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.TryGetValue(cartKey, out var entries) ? [.. entries] : new List<CartEntryDto>());

    public Task SaveEntriesAsync(
        string cartKey,
        IReadOnlyCollection<CartEntryDto> entries,
        CancellationToken cancellationToken = default)
    {
        _store[cartKey] = [.. entries];
        return Task.CompletedTask;
    }

    public Task ClearAsync(string cartKey, CancellationToken cancellationToken = default)
    {
        _store.Remove(cartKey);
        return Task.CompletedTask;
    }
}
