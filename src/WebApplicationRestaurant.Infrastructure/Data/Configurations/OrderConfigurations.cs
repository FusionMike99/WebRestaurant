using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.Domain.Enums;

namespace WebApplicationRestaurant.Infrastructure.Data.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> entity)
    {
        entity.ToTable(t =>
        {
            t.HasCheckConstraint("ck_orders_amount_non_negative", "amount >= 0");
            t.HasCheckConstraint("ck_orders_status_valid", "status IN (1, 2, 3)");
            t.HasCheckConstraint(
                "ck_orders_finish_time_status",
                "(status = 1 AND finish_time IS NULL) OR (status IN (2, 3) AND finish_time IS NOT NULL)");
        });

        entity.Property(e => e.Amount)
            .HasPrecision(18, 2)
            .HasDefaultValue(0m);

        entity.Property(e => e.Status)
            .HasConversion<int>()
            .HasDefaultValue(CustomerOrderStatus.Open);

        entity.Property(e => e.UserId)
            .IsRequired();

        entity.HasIndex(e => new { e.UserId, e.CreateTime });
        entity.HasIndex(e => new { e.Status, e.CreateTime, e.Id })
            .HasDatabaseName("ix_orders_status_create_time_id");
        entity.HasIndex(e => new { e.CreateTime, e.Id })
            .HasDatabaseName("ix_orders_open_create_time_id")
            .HasFilter("status = 1");
        entity.HasIndex(e => new { e.UserId, e.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("ix_orders_user_id_idempotency_key")
            .HasFilter("idempotency_key IS NOT NULL");

        entity.HasOne(o => o.Place)
            .WithMany(p => p.Orders)
            .HasForeignKey(o => o.PlaceId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(o => o.User)
            .WithMany(u => u.Orders)
            .HasForeignKey(o => o.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> entity)
    {
        entity.ToTable("order_items", t =>
        {
            t.HasCheckConstraint("ck_order_items_count_positive", "count > 0");
            t.HasCheckConstraint("ck_order_items_unit_price_non_negative", "unit_price >= 0");
            t.HasCheckConstraint("ck_order_items_status_valid", "status IN (1, 2, 3)");
        });

        entity.HasKey(oi => new { oi.OrderId, oi.DishId });

        entity.Property(oi => oi.Count)
            .HasDefaultValue(1);

        entity.Property(oi => oi.UnitPrice)
            .HasPrecision(18, 2);

        entity.Property(oi => oi.Status)
            .HasConversion<int>()
            .HasDefaultValue(DishPreparationStatus.Awaiting);

        entity.HasIndex(oi => new { oi.OrderId, oi.DishId })
            .HasDatabaseName("ix_order_items_pending_order_id_dish_id")
            .HasFilter("status <> 3");

        entity.HasOne(oi => oi.Order)
            .WithMany(o => o.Items)
            .HasForeignKey(oi => oi.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasOne(oi => oi.Dish)
            .WithMany(d => d.OrderItems)
            .HasForeignKey(oi => oi.DishId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(oi => oi.Cooker)
            .WithMany(u => u.PreparedOrderItems)
            .HasForeignKey(oi => oi.CookerUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class OrderIngredientsConfiguration : IEntityTypeConfiguration<OrderIngredients>
{
    public void Configure(EntityTypeBuilder<OrderIngredients> entity)
    {
        entity.ToTable("order_ingredients", t =>
            t.HasCheckConstraint("ck_order_ingredients_status_valid", "status IN (1, 2, 3)"));

        entity.Property(e => e.Status)
            .HasConversion<int>()
            .HasDefaultValue(IngredientOrderStatus.Open);

        entity.Property(e => e.UserId)
            .IsRequired();

        entity.HasIndex(e => e.CreateDate);
        entity.HasIndex(e => new { e.UserId, e.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("ix_order_ingredients_user_id_idempotency_key")
            .HasFilter("idempotency_key IS NOT NULL");

        entity.HasOne(o => o.User)
            .WithMany(u => u.OrderIngredients)
            .HasForeignKey(o => o.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OrderIngredientsItemConfiguration : IEntityTypeConfiguration<OrderIngredientsItem>
{
    public void Configure(EntityTypeBuilder<OrderIngredientsItem> entity)
    {
        entity.ToTable("order_ingredients_items", t =>
            t.HasCheckConstraint("ck_order_ingredients_items_count_positive", "count > 0"));

        entity.HasKey(i => new { i.IngredientId, i.OrderIngredientsId });

        entity.Property(i => i.Count)
            .HasPrecision(12, 3)
            .HasDefaultValue(1m);

        entity.HasOne(i => i.Ingredient)
            .WithMany(ing => ing.OrderIngredientsItems)
            .HasForeignKey(i => i.IngredientId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(i => i.OrderIngredients)
            .WithMany(o => o.Items)
            .HasForeignKey(i => i.OrderIngredientsId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
