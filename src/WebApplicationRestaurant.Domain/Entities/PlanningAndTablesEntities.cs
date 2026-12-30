namespace WebApplicationRestaurant.Domain.Entities;

public class MenuPlan
{
    public int Id { get; set; }
    public DateOnly PlanStartDate { get; set; }
    public DateOnly PlanEndDate { get; set; }
    public int Revision { get; private set; }
    public uint Version { get; set; }
    public List<Dish> Dishes { get; set; } = [];

    public void IncrementRevision() => Revision++;

    public bool HasValidDateRange() => PlanStartDate <= PlanEndDate;

    public bool Overlaps(DateOnly startDate, DateOnly endDate) =>
        PlanStartDate <= endDate && PlanEndDate >= startDate;
}

public class Place
{
    public int Id { get; set; }
    public int Number { get; set; }
    public bool IsArchived { get; set; }
    public uint Version { get; set; }

    public List<Order> Orders { get; set; } = [];
    public List<Schedule> Schedules { get; set; } = [];
    public List<Reservation> Reservations { get; set; } = [];
}

public class Reservation
{
    private DateTimeOffset _reserveEndTime;

    public int Id { get; set; }
    public int PlaceId { get; set; }
    public string ReserverName { get; set; } = string.Empty;
    public DateTimeOffset ReserveTime { get; set; }

    public DateTimeOffset ReserveEndTime
    {
        get => _reserveEndTime;
        set
        {
            _reserveEndTime = value;
            if (ReserveBlockedUntil < value)
            {
                ReserveBlockedUntil = value;
            }
        }
    }

    public DateTimeOffset ReserveBlockedUntil { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedByUserId { get; set; }
    public string? CancelledByUserId { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public uint Version { get; set; }

    public Place Place { get; set; } = null!;
    public User? CreatedByUser { get; set; }
    public User? CancelledByUser { get; set; }

    public void Cancel(string? cancelledByUserId = null, DateTimeOffset? cancelledAt = null)
    {
        IsActive = false;
        CancelledByUserId = cancelledByUserId;
        CancelledAt = cancelledAt;
    }
}

public class Schedule
{
    public int Id { get; set; }
    public DateOnly WorkingDate { get; set; }
    public string UserId { get; set; } = string.Empty;
    public int Revision { get; private set; }
    public uint Version { get; set; }

    public User User { get; set; } = null!;
    public List<Place> Places { get; set; } = [];

    public void IncrementRevision() => Revision++;
}
