using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class CompanySettingsConfiguration : IEntityTypeConfiguration<CompanySettings>
{
    public void Configure(EntityTypeBuilder<CompanySettings> builder)
    {
        builder.ToTable("CompanySettings");
        builder.Property(s => s.LogoUrl).HasMaxLength(500);
        builder.Property(s => s.WatermarkUrl).HasMaxLength(500);
        builder.Property(s => s.WatermarkOpacityPercent).HasDefaultValue(30);
        builder.Property(s => s.ShowNextVisitToBranchManager).HasDefaultValue(false);
        builder.Property(s => s.CompanyName).HasMaxLength(200);
        // 2026-10-09 — TEMPORARY «إعادة الزيارة» switch, off by default.
        builder.Property(s => s.AllowAuditRevisit).HasDefaultValue(false);
    }
}
