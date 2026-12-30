using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Infrastructure.Data.Configurations;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> entity)
    {
        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.NormalizedName)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.IsArchived)
            .HasDefaultValue(false);

        entity.HasIndex(e => e.Name)
            .HasFilter("is_archived = false");

        entity.HasIndex(e => e.NormalizedName)
            .IsUnique()
            .HasFilter("is_archived = false");
    }
}

public sealed class DishUnitConfiguration : IEntityTypeConfiguration<DishUnit>
{
    public void Configure(EntityTypeBuilder<DishUnit> entity)
    {
        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.NormalizedName)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.IsArchived)
            .HasDefaultValue(false);

        entity.HasIndex(e => e.Name)
            .HasFilter("is_archived = false");

        entity.HasIndex(e => e.NormalizedName)
            .IsUnique()
            .HasFilter("is_archived = false");
    }
}

public sealed class IngredientUnitConfiguration : IEntityTypeConfiguration<IngredientUnit>
{
    public void Configure(EntityTypeBuilder<IngredientUnit> entity)
    {
        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.NormalizedName)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.IsArchived)
            .HasDefaultValue(false);

        entity.HasIndex(e => e.Name)
            .HasFilter("is_archived = false");

        entity.HasIndex(e => e.NormalizedName)
            .IsUnique()
            .HasFilter("is_archived = false");
    }
}

public sealed class DishConfiguration : IEntityTypeConfiguration<Dish>
{
    public void Configure(EntityTypeBuilder<Dish> entity)
    {
        entity.ToTable(t =>
        {
            t.HasCheckConstraint("ck_dishes_cost_non_negative", "cost >= 0");
            t.HasCheckConstraint("ck_dishes_weight_positive", "weight > 0");
        });

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(150);

        entity.Property(e => e.NormalizedName)
            .IsRequired()
            .HasMaxLength(150);

        entity.Property(e => e.Weight)
            .HasPrecision(12, 3);

        entity.Property(e => e.Cost)
            .HasPrecision(18, 2);

        entity.Property(e => e.IsArchived)
            .HasDefaultValue(false);

        entity.Property(e => e.Revision)
            .HasDefaultValue(0);

        entity.HasIndex(e => e.Name)
            .HasFilter("is_archived = false");

        entity.HasIndex(e => e.NormalizedName)
            .IsUnique()
            .HasFilter("is_archived = false");

        entity.HasOne(d => d.Category)
            .WithMany(c => c.Dishes)
            .HasForeignKey(d => d.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(d => d.DishUnit)
            .WithMany(u => u.Dishes)
            .HasForeignKey(d => d.DishUnitId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class IngredientConfiguration : IEntityTypeConfiguration<Ingredient>
{
    public void Configure(EntityTypeBuilder<Ingredient> entity)
    {
        entity.ToTable(t =>
            t.HasCheckConstraint("ck_ingredients_count_non_negative", "count >= 0"));

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(150);

        entity.Property(e => e.NormalizedName)
            .IsRequired()
            .HasMaxLength(150);

        entity.Property(e => e.Count)
            .HasPrecision(12, 3);

        entity.Property(e => e.IsArchived)
            .HasDefaultValue(false);

        entity.HasIndex(e => e.Name)
            .HasFilter("is_archived = false");

        entity.HasIndex(e => e.NormalizedName)
            .IsUnique()
            .HasFilter("is_archived = false");

        entity.HasOne(i => i.IngredientUnit)
            .WithMany(u => u.Ingredients)
            .HasForeignKey(i => i.IngredientUnitId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RecipeItemConfiguration : IEntityTypeConfiguration<RecipeItem>
{
    public void Configure(EntityTypeBuilder<RecipeItem> entity)
    {
        entity.ToTable("recipe_items", t =>
            t.HasCheckConstraint("ck_recipe_items_quantity_positive", "quantity > 0"));

        entity.HasKey(r => new { r.DishId, r.IngredientId });

        entity.Property(r => r.Quantity)
            .HasPrecision(12, 3)
            .HasDefaultValue(1m);

        entity.HasOne(r => r.Dish)
            .WithMany(d => d.RecipeItems)
            .HasForeignKey(r => r.DishId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasOne(r => r.Ingredient)
            .WithMany(i => i.RecipeItems)
            .HasForeignKey(r => r.IngredientId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
