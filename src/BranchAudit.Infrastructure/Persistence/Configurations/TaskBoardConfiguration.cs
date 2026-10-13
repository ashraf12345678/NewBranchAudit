using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-10-12: Trello board («المهام») — labels, checklist items, attachments. Soft delete everywhere (IsActive).

public class TaskLabelConfiguration : IEntityTypeConfiguration<TaskLabel>
{
    public void Configure(EntityTypeBuilder<TaskLabel> builder)
    {
        builder.Property(l => l.Name).IsRequired().HasMaxLength(40);
        builder.Property(l => l.NameEn).HasMaxLength(40);
        builder.Property(l => l.ColorKey).IsRequired().HasMaxLength(20).HasDefaultValue(TaskLabelColors.Navy);
        builder.Property(l => l.CreatedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(l => l.IsActive).HasDefaultValue(true).HasSentinel(true);

        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(l => l.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(l => l.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

// 2026-10-13: a user's own «مهامي» columns. WorkTask.ColumnId → TaskColumns (Restrict; columns are only soft-deleted).
public class TaskColumnConfiguration : IEntityTypeConfiguration<TaskColumn>
{
    public void Configure(EntityTypeBuilder<TaskColumn> builder)
    {
        builder.Property(c => c.UserId).IsRequired().HasMaxLength(450);
        builder.Property(c => c.Name).HasMaxLength(60);
        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20).HasDefaultValue(WorkTaskStatus.Pending);
        builder.Property(c => c.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(c => new { c.UserId, c.IsActive, c.Position });
        // One untouched default per kind: two first board requests at once can't both create the defaults.
        builder.HasIndex(c => new { c.UserId, c.Kind }).IsUnique().HasFilter("[Name] IS NULL AND [IsActive] = 1");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class WorkTaskLabelConfiguration : IEntityTypeConfiguration<WorkTaskLabel>
{
    public void Configure(EntityTypeBuilder<WorkTaskLabel> builder)
    {
        // BatchId is the conversation/batch key shared by several WorkTask rows, so it can't be a FK.
        builder.HasIndex(l => new { l.BatchId, l.TaskLabelId }).IsUnique();
        builder.HasOne(l => l.TaskLabel)
            .WithMany()
            .HasForeignKey(l => l.TaskLabelId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class TaskChecklistItemConfiguration : IEntityTypeConfiguration<TaskChecklistItem>
{
    public void Configure(EntityTypeBuilder<TaskChecklistItem> builder)
    {
        builder.Property(i => i.Text).IsRequired().HasMaxLength(300);
        builder.Property(i => i.DoneByUserId).HasMaxLength(450);
        builder.Property(i => i.AssignedToUserId).HasMaxLength(450);
        builder.Property(i => i.CreatedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(i => i.IsActive).HasDefaultValue(true).HasSentinel(true);

        // Cascade: a WorkTask copy is only ever hard-deleted by the «إعادة الزيارة» cleanup of untouched
        // audit-generated tasks (SubmitAuditCommandHandler), and then its items go with it.
        builder.HasOne(i => i.WorkTask)
            .WithMany(t => t.ChecklistItems)
            .HasForeignKey(i => i.WorkTaskId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(i => i.AssignedToUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(i => new { i.WorkTaskId, i.Order });
    }
}

public class TaskAttachmentConfiguration : IEntityTypeConfiguration<TaskAttachment>
{
    public void Configure(EntityTypeBuilder<TaskAttachment> builder)
    {
        builder.Ignore(a => a.IsImage);
        builder.Property(a => a.FilePath).IsRequired().HasMaxLength(500);
        builder.Property(a => a.FileName).IsRequired().HasMaxLength(255);
        builder.Property(a => a.ContentType).IsRequired().HasMaxLength(100);
        builder.Property(a => a.UploadedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.IsActive).HasDefaultValue(true).HasSentinel(true);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(a => a.UploadedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TaskComment>()
            .WithMany()
            .HasForeignKey(a => a.CommentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.BatchId, a.IsActive });
    }
}
