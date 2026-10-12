using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(u => u.FullName).IsRequired().HasMaxLength(200);

        // 2026-10-02: password onboarding. Default false so existing rows are unaffected.
        builder.Property(u => u.MustChangePassword).HasDefaultValue(false);
        builder.Property(u => u.InviteCreatedByUserId).HasMaxLength(450);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(u => u.ManagedBranchId)
            .OnDelete(DeleteBehavior.Restrict);

        // 2026-09-16: department (team) membership + management — same no-navigation-property
        // shadow-FK pattern as ManagedBranchId above. Two distinct relationships to the same
        // principal (Department) are fine as long as each names its own dependent FK property.
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(u => u.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(u => u.ManagedDepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        // 2026-10-09: the employee's position (same no-navigation pattern).
        builder.HasOne<Position>()
            .WithMany()
            .HasForeignKey(u => u.PositionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
