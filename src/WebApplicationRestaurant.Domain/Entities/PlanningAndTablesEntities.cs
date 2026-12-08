namespace WebApplicationRestaurant.Domain.Entities;

public class MenuPlan
{
    public int Id { get; set; }
    public DateOnly PlanStartDate { get; set; }
    public DateOnly PlanEndDate { get; set; }
    public uint Version { get; set; }
    public List<Dish> Dishes { get; set; } = [];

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
    public int Id { get; set; }
    public int PlaceId { get; set; }
    public string ReserverName { get; set; } = string.Empty;
    public DateTimeOffset ReserveTime { get; set; }
    public DateTimeOffset ReserveEndTime { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public uint Version { get; set; }

    public Place Place { get; set; } = null!;

    public void Cancel() => IsActive = false;
}

public class Schedule
{
    public int Id { get; set; }
    public DateOnly WorkingDate { get; set; }
    public string UserId { get; set; } = string.Empty;

    public User User { get; set; } = null!;
    public List<Place> Places { get; set; } = [];
}
