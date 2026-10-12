using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

/// <summary>2026-10-09 (positions plan, phase 1): positions + their permission grants.</summary>
public class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> builder)
    {
        builder.Property(p => p.Name).IsRequired().HasMaxLength(200);
        builder.Property(p => p.NameEn).HasMaxLength(200);
        builder.Property(p => p.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(p => p.LegacyRole).HasConversion<string>().HasMaxLength(30);

        builder.HasOne(p => p.Department)
            .WithMany()
            .HasForeignKey(p => p.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.ReportsTo)
            .WithMany()
            .HasForeignKey(p => p.ReportsToPositionId)
            .OnDelete(DeleteBehavior.Restrict);

        // One «مدير القسم» position per department (among active positions).
        builder.HasIndex(p => p.DepartmentId)
            .IsUnique()
            .HasFilter("[IsDepartmentManager] = 1 AND [IsActive] = 1 AND [DepartmentId] IS NOT NULL")
            .HasDatabaseName("IX_Positions_OneManagerPerDepartment");

        // Each role has at most one seeded position.
        builder.HasIndex(p => p.LegacyRole).IsUnique().HasFilter("[LegacyRole] IS NOT NULL");
        builder.HasIndex(p => p.ReportsToPositionId);
    }
}

public class PositionPermissionConfiguration : IEntityTypeConfiguration<PositionPermission>
{
    public void Configure(EntityTypeBuilder<PositionPermission> builder)
    {
        builder.Property(p => p.PermissionKey).IsRequired().HasMaxLength(64);
        builder.Property(p => p.Scope).HasConversion<string>().HasMaxLength(20).HasDefaultValue(PermissionScope.Own);

        builder.HasOne(p => p.Position)
            .WithMany(p => p.Permissions)
            .HasForeignKey(p => p.PositionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => new { p.PositionId, p.PermissionKey }).IsUnique();
    }
}

/// <summary>2026-10-10 (positions plan, phase 4): «فروعه» branches of a user.</summary>
public class UserBranchConfiguration : IEntityTypeConfiguration<UserBranch>
{
    public void Configure(EntityTypeBuilder<UserBranch> builder)
    {
        builder.Property(x => x.UserId).IsRequired().HasMaxLength(450);
        builder.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BranchAudit.Infrastructure.Identity.ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.UserId, x.BranchId }).IsUnique();
    }
}

/// <summary>2026-10-10 (positions plan, phase 4): escalation steps already sent.</summary>
public class EscalationConfiguration : IEntityTypeConfiguration<Escalation>
{
    public void Configure(EntityTypeBuilder<Escalation> builder)
    {
        builder.Property(x => x.EntityType).HasConversion<string>().HasMaxLength(30).HasDefaultValue(NotificationEntityType.Ticket);
        builder.HasOne<Position>().WithMany().HasForeignKey(x => x.PositionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.Level }).IsUnique();
    }
}
