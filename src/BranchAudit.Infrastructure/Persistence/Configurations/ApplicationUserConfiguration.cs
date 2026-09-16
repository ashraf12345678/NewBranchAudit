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

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(u => u.ManagedBranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
