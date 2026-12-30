using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Infrastructure.Data.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> entity)
    {
        entity.ToTable("asp_net_users");
        entity.HasIndex(u => u.NormalizedEmail)
            .IsUnique()
            .HasFilter("normalized_email IS NOT NULL")
            .HasDatabaseName("email_index");
        entity.HasIndex(u => u.NormalizedUserName).HasDatabaseName("user_name_index");

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.Surname)
            .IsRequired()
            .HasMaxLength(100);

        entity.Property(e => e.IsActive)
            .HasDefaultValue(true);
    }
}

public sealed class IdentityRoleConfiguration : IEntityTypeConfiguration<IdentityRole>
{
    public void Configure(EntityTypeBuilder<IdentityRole> entity)
    {
        entity.ToTable("asp_net_roles");
        entity.HasIndex(r => r.NormalizedName).HasDatabaseName("role_name_index");
    }
}

public sealed class IdentityUserRoleConfiguration : IEntityTypeConfiguration<IdentityUserRole<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserRole<string>> entity) =>
        entity.ToTable("asp_net_user_roles");
}

public sealed class IdentityUserClaimConfiguration : IEntityTypeConfiguration<IdentityUserClaim<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<string>> entity) =>
        entity.ToTable("asp_net_user_claims");
}

public sealed class IdentityUserLoginConfiguration : IEntityTypeConfiguration<IdentityUserLogin<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserLogin<string>> entity) =>
        entity.ToTable("asp_net_user_logins");
}

public sealed class IdentityUserTokenConfiguration : IEntityTypeConfiguration<IdentityUserToken<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserToken<string>> entity) =>
        entity.ToTable("asp_net_user_tokens");
}

public sealed class IdentityRoleClaimConfiguration : IEntityTypeConfiguration<IdentityRoleClaim<string>>
{
    public void Configure(EntityTypeBuilder<IdentityRoleClaim<string>> entity) =>
        entity.ToTable("asp_net_role_claims");
}
