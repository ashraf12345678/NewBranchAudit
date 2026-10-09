using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.Property(n => n.UserId).IsRequired().HasMaxLength(450);
        builder.Property(n => n.Message).IsRequired().HasMaxLength(500);
        builder.Property(n => n.RelatedEntityType).HasConversion<string>().HasMaxLength(20);

        // Real FK to the user, no navigation property (same pattern as ManagedBranchId).
        // RelatedEntityId is intentionally NOT a FK — it's polymorphic (Ticket/Task/Visit).
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(n => n.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // The header bell's queries: unread count + newest-first list, always for one user.
        builder.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt });
    }
}
