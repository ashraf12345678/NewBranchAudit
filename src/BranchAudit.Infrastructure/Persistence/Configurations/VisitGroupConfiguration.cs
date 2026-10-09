using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

/// <summary>2026-10-09: «زيارة مجمّعة» — see VisitGroup.cs. Its parts are Visits (Visit.VisitGroupId,
/// configured here from the group side).</summary>
public class VisitGroupConfiguration : IEntityTypeConfiguration<VisitGroup>
{
    public void Configure(EntityTypeBuilder<VisitGroup> builder)
    {
        builder.Property(g => g.CreatedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(g => g.RecurrenceType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(RecurrenceType.None);
        builder.Property(g => g.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(VisitGroupStatus.InProgress);
        builder.Property(g => g.CombinedScore).HasColumnType("decimal(5,2)");
        builder.Property(g => g.ClosedByUserId).HasMaxLength(450);
        builder.Property(g => g.RescheduledByUserId).HasMaxLength(450);
        builder.Property(g => g.CancelledByUserId).HasMaxLength(450);

        builder.HasOne(g => g.Branch)
            .WithMany()
            .HasForeignKey(g => g.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(g => g.Parts)
            .WithOne(v => v.VisitGroup)
            .HasForeignKey(v => v.VisitGroupId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(g => new { g.BranchId, g.ScheduledDate });
        builder.HasIndex(g => g.RecurrenceGroupId);
        // ScoredResults reads only closed groups with a score.
        builder.HasIndex(g => g.Status);
    }
}
