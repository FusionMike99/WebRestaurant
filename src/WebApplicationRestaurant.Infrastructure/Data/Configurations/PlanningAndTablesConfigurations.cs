using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Infrastructure.Data.Configurations;

public sealed class MenuPlanConfiguration : IEntityTypeConfiguration<MenuPlan>
{
    public void Configure(EntityTypeBuilder<MenuPlan> entity)
    {
        entity.ToTable(t =>
            t.HasCheckConstraint("ck_menu_plans_valid_range", "plan_start_date <= plan_end_date"));

        entity.Property(e => e.Revision)
            .HasDefaultValue(0);

        entity.HasIndex(e => new { e.PlanStartDate, e.PlanEndDate });

        entity.HasMany(mp => mp.Dishes)
            .WithMany(d => d.MenuPlans)
            .UsingEntity(j => j.ToTable("menu_plan_items"));
    }
}

public sealed class PlaceConfiguration : IEntityTypeConfiguration<Place>
{
    public void Configure(EntityTypeBuilder<Place> entity)
    {
        entity.ToTable(t =>
            t.HasCheckConstraint("ck_places_number_positive", "number > 0"));

        entity.Property(e => e.IsArchived)
            .HasDefaultValue(false);

        entity.HasIndex(e => e.Number)
            .IsUnique()
            .HasFilter("is_archived = false");
    }
}

public sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> entity)
    {
        entity.ToTable("reservations", t =>
            t.HasCheckConstraint(
                "ck_reservations_valid_range",
                "reserve_time < reserve_end_time AND reserve_end_time <= reserve_blocked_until"));

        entity.Property(e => e.ReserverName)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.IsActive)
            .HasDefaultValue(true);

        entity.HasIndex(e => new { e.PlaceId, e.ReserveEndTime, e.ReserveTime })
            .HasDatabaseName("ix_reservations_active_place_end_time")
            .HasFilter("is_active = true")
            .IncludeProperties(r => new { r.ReserverName });

        entity.HasIndex(e => new { e.PlaceId, e.IsActive, e.ReserveTime });

        entity.HasOne(r => r.Place)
            .WithMany(p => p.Reservations)
            .HasForeignKey(r => r.PlaceId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(r => r.CreatedByUser)
            .WithMany(u => u.CreatedReservations)
            .HasForeignKey(r => r.CreatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        entity.HasOne(r => r.CancelledByUser)
            .WithMany(u => u.CancelledReservations)
            .HasForeignKey(r => r.CancelledByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class ScheduleConfiguration : IEntityTypeConfiguration<Schedule>
{
    public void Configure(EntityTypeBuilder<Schedule> entity)
    {
        entity.Property(e => e.UserId)
            .IsRequired();

        entity.Property(e => e.Revision)
            .HasDefaultValue(0);

        entity.HasIndex(e => new { e.UserId, e.WorkingDate }).IsUnique();

        entity.HasOne(s => s.User)
            .WithMany(u => u.Schedules)
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasMany(s => s.Places)
            .WithMany(p => p.Schedules)
            .UsingEntity(j => j.ToTable("schedule_places"));
    }
}
