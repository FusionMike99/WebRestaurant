namespace WebApplicationRestaurant.Application.Common;

public interface IRestaurantClock
{
    DateTimeOffset UtcNow { get; }
    DateTimeOffset LocalNow { get; }
    DateOnly Today { get; }
    TimeZoneInfo TimeZone { get; }

    DateTimeOffset ToRestaurantTime(DateTimeOffset utcTime);
    DateTimeOffset ToUtc(DateTime localTime);
}

public sealed class RestaurantClock : IRestaurantClock
{
    private readonly TimeProvider _timeProvider;

    public TimeZoneInfo TimeZone { get; }

    public RestaurantClock(TimeProvider timeProvider, string? timeZoneId = null)
    {
        _timeProvider = timeProvider;
        TimeZone = ResolveTimeZone(timeZoneId);
    }

    public DateTimeOffset UtcNow => _timeProvider.GetUtcNow();

    public DateTimeOffset LocalNow => TimeZoneInfo.ConvertTime(UtcNow, TimeZone);

    public DateOnly Today => DateOnly.FromDateTime(LocalNow.DateTime);

    public DateTimeOffset ToRestaurantTime(DateTimeOffset utcTime) =>
        TimeZoneInfo.ConvertTime(utcTime, TimeZone);

    public DateTimeOffset ToUtc(DateTime localTime)
    {
        if (localTime.Kind == DateTimeKind.Utc)
        {
            return new DateTimeOffset(localTime, TimeSpan.Zero);
        }

        var unspecified = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);

        // Handle DST invalid (spring-forward gap) time gracefully by moving forward to valid local time.
        if (TimeZone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        var offset = TimeZone.GetUtcOffset(unspecified);
        return new DateTimeOffset(unspecified, offset).ToUniversalTime();
    }

    public static TimeZoneInfo ResolveTimeZone(string? preferredTimeZoneId)
    {
        string?[] candidates =
        [
            preferredTimeZoneId,
            "Europe/Kyiv",
            "Europe/Kiev",
            "FLE Standard Time"
        ];

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate)
                && TimeZoneInfo.TryFindSystemTimeZoneById(candidate.Trim(), out var tz))
            {
                return tz;
            }
        }

        return TimeZoneInfo.Utc;
    }
}
