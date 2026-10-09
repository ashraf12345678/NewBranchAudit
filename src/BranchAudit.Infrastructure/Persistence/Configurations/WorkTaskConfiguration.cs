using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class WorkTaskConfiguration : IEntityTypeConfiguration<WorkTask>
{
    public void Configure(EntityTypeBuilder<WorkTask> builder)
    {
        builder.ToTable("WorkTasks");

        builder.Property(t => t.Title).IsRequired().HasMaxLength(200);
        builder.Property(t => t.Description).HasMaxLength(2000);
        builder.Property(t => t.AssignedToUserId).IsRequired().HasMaxLength(450);
        builder.Property(t => t.CreatedByUserId).IsRequired().HasMaxLength(450);
        // Explicit default — without it EF generates defaultValue: "" for an enum-as-string column
        // (see AuditQuestionConfiguration.QuestionType for the same fix).
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(WorkTaskStatus.Pending);

        // Two FKs to the same principal: both Restrict (SQL Server rejects multiple cascade paths).
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(t => t.AssignedToUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(t => t.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // "مهامي": the assignee's pending tasks.
        builder.HasIndex(t => new { t.AssignedToUserId, t.Status });

        // 2026-09-26: task targets (person / team / all branches / one branch).
        builder.Property(t => t.Target).HasConversion<string>().HasMaxLength(20).HasDefaultValue(WorkTaskTarget.Person);
        builder.HasOne(t => t.Branch)
            .WithMany()
            .HasForeignKey(t => t.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.BatchId);
    }
}
