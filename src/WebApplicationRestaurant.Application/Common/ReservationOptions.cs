namespace WebApplicationRestaurant.Application.Common;

public sealed class ReservationOptions
{
    public const string SectionName = "Restaurant";

    public int ReservationDurationMinutes { get; set; } = 120;
    public int ReservationBufferMinutes { get; set; } = 15;

    public TimeSpan Duration => TimeSpan.FromMinutes(Math.Max(1, ReservationDurationMinutes));
    public TimeSpan BufferDuration => TimeSpan.FromMinutes(Math.Max(0, ReservationBufferMinutes));
    public TimeSpan TotalBlockedDuration => Duration + BufferDuration;
}
