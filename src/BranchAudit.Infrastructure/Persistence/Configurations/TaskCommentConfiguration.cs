using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class TaskCommentConfiguration : IEntityTypeConfiguration<TaskComment>
{
    public void Configure(EntityTypeBuilder<TaskComment> builder)
    {
        builder.Property(c => c.AuthorUserId).IsRequired().HasMaxLength(450);
        builder.Property(c => c.Body).IsRequired().HasMaxLength(2000);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(c => c.AuthorUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // BatchId is a conversation key shared by several WorkTask rows, so it can't be a FK;
        // the thread is always read as "all comments of this batch, oldest first".
        builder.HasIndex(c => new { c.BatchId, c.CreatedAt });
    }
}
