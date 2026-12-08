using WebApplicationRestaurant.Application.Common;

namespace WebApplicationRestaurant.UnitTests.Common;

public sealed class RestaurantClockTests
{
    [Test]
    public async Task RestaurantClock_ConvertsWinterAndSummerKyivTimesAndBoundaryDates()
    {
        var winterTime = new FixedClockTimeProvider(new DateTimeOffset(2026, 1, 15, 22, 30, 0, TimeSpan.Zero));
        var winterClock = new RestaurantClock(winterTime, "Europe/Kyiv");

        var summerTime = new FixedClockTimeProvider(new DateTimeOffset(2026, 7, 15, 21, 30, 0, TimeSpan.Zero));
        var summerClock = new RestaurantClock(summerTime, "Europe/Kyiv");

        var fallbackClock = new RestaurantClock(winterTime, "Invalid/Timezone_Id");

        using (Assert.Multiple())
        {
            await Assert.That(winterClock.LocalNow.Offset).IsEqualTo(TimeSpan.FromHours(2));
            await Assert.That(winterClock.Today).IsEqualTo(new DateOnly(2026, 1, 16));

            await Assert.That(summerClock.LocalNow.Offset).IsEqualTo(TimeSpan.FromHours(3));
            await Assert.That(summerClock.Today).IsEqualTo(new DateOnly(2026, 7, 16));

            await Assert.That(fallbackClock.TimeZone.Id).IsEqualTo("Europe/Kyiv");
        }
    }

    [Test]
    public async Task ToUtc_HandlesDstSpringForwardGapWithoutThrowing()
    {
        var timeProvider = new FixedClockTimeProvider(new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.Zero));
        var clock = new RestaurantClock(timeProvider, "Europe/Kyiv");

        // 03:30 Kyiv on 2026-03-29 is inside the spring-forward DST gap.
        var converted = clock.ToUtc(new DateTime(2026, 3, 29, 3, 30, 0, DateTimeKind.Unspecified));

        await Assert.That(converted.Offset).IsEqualTo(TimeSpan.Zero);
        await Assert.That(converted.Hour).IsEqualTo(1);
    }

    private sealed class FixedClockTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
