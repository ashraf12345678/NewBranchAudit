using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-10-02: Employee Assessments (التقييمات). One file for the feature's entities (v2: parts, rubric,
// sections, bands and their attempt snapshots).
// Enums are strings with an explicit HasDefaultValue (otherwise EF generates defaultValue: "" — see
// AuditQuestionConfiguration). Deletes are Restrict everywhere a bank row could take snapshot data
// with it; only an attempt's own snapshot rows (and a question's own parts, an exam's own sections,
// picks, rules and bands) cascade. Points: decimal(6,1) (step 0.5); numeric answers: decimal(18,4).

public class AssessmentCategoryConfiguration : IEntityTypeConfiguration<AssessmentCategory>
{
    public void Configure(EntityTypeBuilder<AssessmentCategory> builder)
    {
        builder.Property(c => c.Name).IsRequired().HasMaxLength(200);
        builder.Property(c => c.NameEn).HasMaxLength(200);
        builder.Property(c => c.RelatedAuditCategoryName).HasMaxLength(200);
        builder.Property(c => c.IsActive).HasDefaultValue(true).HasSentinel(true);
    }
}

public class AssessmentQuestionConfiguration : IEntityTypeConfiguration<AssessmentQuestion>
{
    public void Configure(EntityTypeBuilder<AssessmentQuestion> builder)
    {
        builder.Property(q => q.Stem).IsRequired().HasMaxLength(4000);
        builder.Property(q => q.StemEn).HasMaxLength(4000);
        builder.Property(q => q.ImagePath).HasMaxLength(500);
        builder.Property(q => q.Explanation).HasMaxLength(2000);
        builder.Property(q => q.ExplanationEn).HasMaxLength(2000);
        builder.Property(q => q.SkillType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentSkillType.Concept);
        builder.Property(q => q.Points).HasColumnType("decimal(6,1)");
        builder.Property(q => q.IsActive).HasDefaultValue(true).HasSentinel(true);

        builder.HasOne(q => q.Category)
            .WithMany(c => c.Questions)
            .HasForeignKey(q => q.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(q => new { q.CategoryId, q.IsActive });
    }
}

public class AssessmentQuestionPartConfiguration : IEntityTypeConfiguration<AssessmentQuestionPart>
{
    public void Configure(EntityTypeBuilder<AssessmentQuestionPart> builder)
    {
        builder.Property(p => p.Label).HasMaxLength(10);
        builder.Property(p => p.Prompt).HasMaxLength(2000);
        builder.Property(p => p.PromptEn).HasMaxLength(2000);
        builder.Property(p => p.Type).HasConversion<string>().HasMaxLength(30).HasDefaultValue(AssessmentPartType.SingleChoice);
        builder.Property(p => p.Points).HasColumnType("decimal(6,1)");
        builder.Property(p => p.NumericAnswer).HasColumnType("decimal(18,4)");
        builder.Property(p => p.NumericTolerance).HasColumnType("decimal(18,4)");
        builder.Property(p => p.Unit).HasMaxLength(50);
        builder.Property(p => p.UnitEn).HasMaxLength(50);
        builder.Property(p => p.ModelAnswer).HasMaxLength(4000);
        builder.Property(p => p.ModelAnswerEn).HasMaxLength(4000);
        builder.Property(p => p.MaxChars).HasDefaultValue(3000).HasSentinel(3000);
        builder.Property(p => p.ChoicePoints).HasColumnType("decimal(6,1)");

        // Parts belong to their question (edited as a set); attempts keep their own snapshot copies.
        builder.HasOne(p => p.Question)
            .WithMany(q => q.Parts)
            .HasForeignKey(p => p.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => new { p.QuestionId, p.Order });
    }
}

public class AssessmentOptionConfiguration : IEntityTypeConfiguration<AssessmentOption>
{
    public void Configure(EntityTypeBuilder<AssessmentOption> builder)
    {
        builder.Property(o => o.Text).IsRequired().HasMaxLength(500);
        builder.Property(o => o.TextEn).HasMaxLength(500);

        builder.HasOne(o => o.Part)
            .WithMany(p => p.Options)
            .HasForeignKey(o => o.PartId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AssessmentRubricItemConfiguration : IEntityTypeConfiguration<AssessmentRubricItem>
{
    public void Configure(EntityTypeBuilder<AssessmentRubricItem> builder)
    {
        builder.Property(r => r.Text).IsRequired().HasMaxLength(500);
        builder.Property(r => r.TextEn).HasMaxLength(500);
        builder.Property(r => r.Points).HasColumnType("decimal(6,1)");
        builder.Property(r => r.ModelAnswer).HasMaxLength(2000);
        builder.Property(r => r.ModelAnswerEn).HasMaxLength(2000);

        builder.HasOne(r => r.Part)
            .WithMany(p => p.RubricItems)
            .HasForeignKey(r => r.PartId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AssessmentConfiguration : IEntityTypeConfiguration<Assessment>
{
    public void Configure(EntityTypeBuilder<Assessment> builder)
    {
        builder.ToTable("Assessments");

        builder.Property(a => a.Name).IsRequired().HasMaxLength(200);
        builder.Property(a => a.NameEn).HasMaxLength(200);
        builder.Property(a => a.Instructions).HasMaxLength(2000);
        builder.Property(a => a.PassingPercent).HasDefaultValue(70).HasSentinel(70);
        builder.Property(a => a.MaxAttempts).HasDefaultValue(1).HasSentinel(1);
        builder.Property(a => a.ShowResultImmediately).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentStatus.Draft);
        builder.Property(a => a.CreatedByUserId).IsRequired().HasMaxLength(450);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(a => a.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => a.Status);
    }
}

public class AssessmentSectionConfiguration : IEntityTypeConfiguration<AssessmentSection>
{
    public void Configure(EntityTypeBuilder<AssessmentSection> builder)
    {
        builder.Property(s => s.Name).IsRequired().HasMaxLength(200);
        builder.Property(s => s.NameEn).HasMaxLength(200);

        builder.HasOne(s => s.Assessment)
            .WithMany(a => a.Sections)
            .HasForeignKey(s => s.AssessmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.AssessmentId, s.Order });
    }
}

public class AssessmentResultBandConfiguration : IEntityTypeConfiguration<AssessmentResultBand>
{
    public void Configure(EntityTypeBuilder<AssessmentResultBand> builder)
    {
        builder.Property(b => b.Label).IsRequired().HasMaxLength(100);
        builder.Property(b => b.LabelEn).HasMaxLength(100);
        builder.Property(b => b.Description).HasMaxLength(500);
        builder.Property(b => b.DescriptionEn).HasMaxLength(500);
        builder.Property(b => b.Tone).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentBandTone.Success);

        builder.HasOne(b => b.Assessment)
            .WithMany(a => a.Bands)
            .HasForeignKey(b => b.AssessmentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AssessmentFixedQuestionConfiguration : IEntityTypeConfiguration<AssessmentFixedQuestion>
{
    public void Configure(EntityTypeBuilder<AssessmentFixedQuestion> builder)
    {
        // Cascade comes through the section; the direct exam FK must not cascade too (SQL Server
        // rejects two cascade paths Assessment → FixedQuestion). Exams are never hard-deleted anyway.
        builder.HasOne(f => f.Assessment)
            .WithMany(a => a.FixedQuestions)
            .HasForeignKey(f => f.AssessmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(f => f.Section)
            .WithMany(s => s.FixedQuestions)
            .HasForeignKey(f => f.SectionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(f => f.Question)
            .WithMany()
            .HasForeignKey(f => f.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        // A question appears once per exam, whatever the section.
        builder.HasIndex(f => new { f.AssessmentId, f.QuestionId }).IsUnique();
    }
}

public class AssessmentCategoryRuleConfiguration : IEntityTypeConfiguration<AssessmentCategoryRule>
{
    public void Configure(EntityTypeBuilder<AssessmentCategoryRule> builder)
    {
        builder.Property(r => r.QuestionPoints).HasColumnType("decimal(6,1)");

        builder.HasOne(r => r.Assessment)
            .WithMany(a => a.CategoryRules)
            .HasForeignKey(r => r.AssessmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Section)
            .WithMany(s => s.CategoryRules)
            .HasForeignKey(r => r.SectionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(r => r.Category)
            .WithMany()
            .HasForeignKey(r => r.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => r.AssessmentId);
        builder.HasIndex(r => new { r.SectionId, r.CategoryId, r.QuestionPoints }).IsUnique();
    }
}

public class AssessmentAssignmentConfiguration : IEntityTypeConfiguration<AssessmentAssignment>
{
    public void Configure(EntityTypeBuilder<AssessmentAssignment> builder)
    {
        builder.Property(a => a.AssignedToUserId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.AssignedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.CancelledByUserId).HasMaxLength(450);
        builder.Property(a => a.Recurrence).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentRecurrence.None);

        builder.HasOne(a => a.Assessment)
            .WithMany(x => x.Assignments)
            .HasForeignKey(a => a.AssessmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.BranchSnapshot)
            .WithMany()
            .HasForeignKey(a => a.BranchIdSnapshot)
            .OnDelete(DeleteBehavior.Restrict);

        // Two FKs to the same principal: both Restrict (SQL Server rejects multiple cascade paths).
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(a => a.AssignedToUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(a => a.AssignedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // «تقييماتي», «مطلوب منك النهارده», reminders: one user's assignments by due date.
        builder.HasIndex(a => new { a.AssignedToUserId, a.DueDate });
        builder.HasIndex(a => a.AssessmentId);
        // One occurrence per user per date in a recurring series: two requests topping up the same
        // series at once can't both insert the next one (the loser's insert fails and is dropped).
        builder.HasIndex(a => new { a.RecurrenceGroupId, a.AssignedToUserId, a.DueDate })
            .IsUnique()
            .HasFilter("[RecurrenceGroupId] IS NOT NULL");
    }
}

public class AssessmentAttemptConfiguration : IEntityTypeConfiguration<AssessmentAttempt>
{
    public void Configure(EntityTypeBuilder<AssessmentAttempt> builder)
    {
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentAttemptStatus.InProgress);
        builder.Property(a => a.ScorePercent).HasColumnType("decimal(5,1)");
        builder.Property(a => a.TotalPoints).HasColumnType("decimal(7,1)");
        builder.Property(a => a.MaxPoints).HasColumnType("decimal(7,1)");
        builder.Property(a => a.BandLabel).HasMaxLength(100);
        builder.Property(a => a.BandLabelEn).HasMaxLength(100);
        builder.Property(a => a.BandTone).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentBandTone.Success);
        builder.Property(a => a.GraderComment).HasMaxLength(2000);
        builder.Property(a => a.GradedByUserId).HasMaxLength(450);

        builder.HasOne(a => a.Assignment)
            .WithMany(x => x.Attempts)
            .HasForeignKey(a => a.AssignmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.TrainingTask)
            .WithMany()
            .HasForeignKey(a => a.TrainingTaskId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(a => a.AssignmentId);
        // A second concurrent «ابدأ» for the same attempt number fails instead of creating a duplicate.
        builder.HasIndex(a => new { a.AssignmentId, a.AttemptNumber }).IsUnique();
        // Lazy auto-submit sweep: unsubmitted attempts past their deadline.
        builder.HasIndex(a => new { a.SubmittedAt, a.DeadlineAt });
        // The grading queue («بانتظار التصحيح»).
        builder.HasIndex(a => a.Status);
    }
}

public class AssessmentAttemptSectionConfiguration : IEntityTypeConfiguration<AssessmentAttemptSection>
{
    public void Configure(EntityTypeBuilder<AssessmentAttemptSection> builder)
    {
        builder.Property(s => s.NameSnapshot).IsRequired().HasMaxLength(200);
        builder.Property(s => s.NameEnSnapshot).HasMaxLength(200);
        builder.Property(s => s.MaxPoints).HasColumnType("decimal(7,1)");
        builder.Property(s => s.Score).HasColumnType("decimal(7,1)");

        builder.HasOne(s => s.Attempt)
            .WithMany(a => a.Sections)
            .HasForeignKey(s => s.AttemptId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.AttemptId, s.Order });
    }
}

public class AssessmentAttemptQuestionConfiguration : IEntityTypeConfiguration<AssessmentAttemptQuestion>
{
    public void Configure(EntityTypeBuilder<AssessmentAttemptQuestion> builder)
    {
        builder.Property(q => q.CategoryNameSnapshot).IsRequired().HasMaxLength(200);
        builder.Property(q => q.CategoryNameEnSnapshot).HasMaxLength(200);
        builder.Property(q => q.StemSnapshot).IsRequired().HasMaxLength(4000);
        builder.Property(q => q.StemEnSnapshot).HasMaxLength(4000);
        builder.Property(q => q.ImagePathSnapshot).HasMaxLength(500);
        builder.Property(q => q.ExplanationSnapshot).HasMaxLength(2000);
        builder.Property(q => q.ExplanationEnSnapshot).HasMaxLength(2000);
        builder.Property(q => q.SkillType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssessmentSkillType.Concept);
        builder.Property(q => q.Points).HasColumnType("decimal(6,1)");
        builder.Property(q => q.AwardedPoints).HasColumnType("decimal(6,1)");

        builder.HasOne(q => q.Attempt)
            .WithMany(a => a.Questions)
            .HasForeignKey(q => q.AttemptId)
            .OnDelete(DeleteBehavior.Cascade);

        // Cascade comes through the attempt; the section FK must not cascade too (two paths).
        builder.HasOne(q => q.AttemptSection)
            .WithMany(s => s.Questions)
            .HasForeignKey(q => q.AttemptSectionId)
            .OnDelete(DeleteBehavior.Restrict);

        // No cascade from the bank into snapshots (questions are only ever soft-deleted anyway).
        builder.HasOne(q => q.SourceQuestion)
            .WithMany()
            .HasForeignKey(q => q.SourceQuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(q => new { q.AttemptId, q.Order });
        builder.HasIndex(q => q.SourceQuestionId);
    }
}

public class AssessmentAttemptPartConfiguration : IEntityTypeConfiguration<AssessmentAttemptPart>
{
    public void Configure(EntityTypeBuilder<AssessmentAttemptPart> builder)
    {
        builder.Property(p => p.Label).HasMaxLength(10);
        builder.Property(p => p.PromptSnapshot).HasMaxLength(2000);
        builder.Property(p => p.PromptEnSnapshot).HasMaxLength(2000);
        builder.Property(p => p.Type).HasConversion<string>().HasMaxLength(30).HasDefaultValue(AssessmentPartType.SingleChoice);
        builder.Property(p => p.Points).HasColumnType("decimal(6,1)");
        builder.Property(p => p.NumericAnswer).HasColumnType("decimal(18,4)");
        builder.Property(p => p.NumericTolerance).HasColumnType("decimal(18,4)");
        builder.Property(p => p.Unit).HasMaxLength(50);
        builder.Property(p => p.UnitEn).HasMaxLength(50);
        builder.Property(p => p.ModelAnswer).HasMaxLength(4000);
        builder.Property(p => p.ModelAnswerEn).HasMaxLength(4000);
        builder.Property(p => p.MaxChars).HasDefaultValue(3000).HasSentinel(3000);
        builder.Property(p => p.ChoicePoints).HasColumnType("decimal(6,1)");
        builder.Property(p => p.NumericValue).HasColumnType("decimal(18,4)");
        builder.Property(p => p.WrittenText).HasMaxLength(10000);
        builder.Property(p => p.AwardedPoints).HasColumnType("decimal(6,1)");
        builder.Property(p => p.ChoiceAwardedPoints).HasColumnType("decimal(6,1)");

        builder.HasOne(p => p.AttemptQuestion)
            .WithMany(q => q.Parts)
            .HasForeignKey(p => p.AttemptQuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => new { p.AttemptQuestionId, p.Order });
    }
}

public class AssessmentAttemptOptionConfiguration : IEntityTypeConfiguration<AssessmentAttemptOption>
{
    public void Configure(EntityTypeBuilder<AssessmentAttemptOption> builder)
    {
        builder.Property(o => o.TextSnapshot).IsRequired().HasMaxLength(500);
        builder.Property(o => o.TextEnSnapshot).HasMaxLength(500);

        builder.HasOne(o => o.AttemptPart)
            .WithMany(p => p.Options)
            .HasForeignKey(o => o.AttemptPartId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AssessmentAttemptRubricItemConfiguration : IEntityTypeConfiguration<AssessmentAttemptRubricItem>
{
    public void Configure(EntityTypeBuilder<AssessmentAttemptRubricItem> builder)
    {
        builder.Property(r => r.TextSnapshot).IsRequired().HasMaxLength(500);
        builder.Property(r => r.TextEnSnapshot).HasMaxLength(500);
        builder.Property(r => r.Points).HasColumnType("decimal(6,1)");
        builder.Property(r => r.ModelAnswer).HasMaxLength(2000);
        builder.Property(r => r.ModelAnswerEn).HasMaxLength(2000);
        builder.Property(r => r.AwardedPoints).HasColumnType("decimal(6,1)");

        builder.HasOne(r => r.AttemptPart)
            .WithMany(p => p.RubricItems)
            .HasForeignKey(r => r.AttemptPartId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
