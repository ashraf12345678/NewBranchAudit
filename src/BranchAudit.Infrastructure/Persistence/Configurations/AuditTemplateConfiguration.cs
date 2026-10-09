using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class AuditTemplateConfiguration : IEntityTypeConfiguration<AuditTemplate>
{
    public void Configure(EntityTypeBuilder<AuditTemplate> builder)
    {
        builder.Property(t => t.Name).IsRequired().HasMaxLength(200);
        builder.Property(t => t.NameEn).HasMaxLength(200);
        builder.Property(t => t.Description).HasMaxLength(1000);

        // 2026-10-02: القوالب الموجودة تفضل محتسبة (default true). HasSentinel(true) ضروري: من غيره
        // EF بيعتبر false "مش متحدد" وما يبعتهوش في الـ INSERT، فالقالب يتحفظ true غصب عنه.
        builder.Property(t => t.IncludeInScoring).HasDefaultValue(true).HasSentinel(true);
    }
}

public class AuditCategoryConfiguration : IEntityTypeConfiguration<AuditCategory>
{
    public void Configure(EntityTypeBuilder<AuditCategory> builder)
    {
        builder.Property(c => c.Name).IsRequired().HasMaxLength(200);
        builder.Property(c => c.NameEn).HasMaxLength(200);

        builder.HasOne(c => c.Template)
            .WithMany(t => t.Categories)
            .HasForeignKey(c => c.TemplateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
