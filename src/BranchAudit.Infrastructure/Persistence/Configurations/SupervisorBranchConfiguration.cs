using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class SupervisorBranchConfiguration : IEntityTypeConfiguration<SupervisorBranch>
{
    public void Configure(EntityTypeBuilder<SupervisorBranch> builder)
    {
        builder.Property(sb => sb.SupervisorId).IsRequired().HasMaxLength(450); // matches Identity Id length

        builder.HasOne(sb => sb.Branch)
            .WithMany(b => b.SupervisorBranches)
            .HasForeignKey(sb => sb.BranchId)
            .OnDelete(DeleteBehavior.Cascade);

        // ممنوع تتكرر نفس العلاقة مشرف/فرع
        builder.HasIndex(sb => new { sb.SupervisorId, sb.BranchId }).IsUnique();
    }
}
