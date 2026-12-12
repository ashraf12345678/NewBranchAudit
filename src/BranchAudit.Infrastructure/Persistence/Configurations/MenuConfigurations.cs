using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-11-28: Menu & recipes (inventory phase 3) — migration AddMenuAndRecipes. No enums. Quantities decimal(18,4) (recipe
// units: 18 g, 0.5 pcs…), size factor decimal(6,3), prices decimal(18,2). Items / branches are Restrict (soft delete only);
// a product's own children (sizes, lines, overrides, branch rows, versions) cascade — products are never hard-deleted either.

public class ProductCategoryConfiguration : IEntityTypeConfiguration<ProductCategory>
{
    public void Configure(EntityTypeBuilder<ProductCategory> builder)
    {
        builder.ToTable("ProductCategories");
        builder.Property(c => c.Name).IsRequired().HasMaxLength(100);
        builder.Property(c => c.NameEn).HasMaxLength(100);
        builder.Property(c => c.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(c => c.CreatedBy).HasMaxLength(450);
        builder.Property(c => c.UpdatedBy).HasMaxLength(450);
    }
}

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products");
        builder.Property(p => p.Name).IsRequired().HasMaxLength(150);
        builder.Property(p => p.NameEn).HasMaxLength(150);
        builder.Property(p => p.Code).HasMaxLength(30);
        builder.Property(p => p.Description).HasMaxLength(500);
        builder.Property(p => p.ImageFile).HasMaxLength(500);
        builder.Property(p => p.ImageContentType).HasMaxLength(100);
        builder.Property(p => p.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(p => p.CreatedBy).HasMaxLength(450);
        builder.Property(p => p.UpdatedBy).HasMaxLength(450);
        builder.HasOne(p => p.Category).WithMany(c => c.Products).HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.Code).IsUnique().HasFilter("[Code] IS NOT NULL");
        builder.HasIndex(p => new { p.CategoryId, p.SortOrder });
    }
}

public class ProductSizeConfiguration : IEntityTypeConfiguration<ProductSize>
{
    public void Configure(EntityTypeBuilder<ProductSize> builder)
    {
        builder.ToTable("ProductSizes");
        builder.Property(s => s.Name).IsRequired().HasMaxLength(50);
        builder.Property(s => s.NameEn).HasMaxLength(50);
        builder.Property(s => s.SizeFactor).HasColumnType("decimal(6,3)"); // C# default 1.000
        builder.Property(s => s.BasePrice).HasColumnType("decimal(18,2)");
        builder.Property(s => s.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(s => s.CreatedBy).HasMaxLength(450);
        builder.Property(s => s.UpdatedBy).HasMaxLength(450);
        builder.HasOne(s => s.Product).WithMany(p => p.Sizes).HasForeignKey(s => s.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint("CK_ProductSizes_SizeFactor", "[SizeFactor] > 0"));
    }
}

public class RecipeLineConfiguration : IEntityTypeConfiguration<RecipeLine>
{
    public void Configure(EntityTypeBuilder<RecipeLine> builder)
    {
        builder.ToTable("RecipeLines");
        builder.Property(l => l.Quantity).HasColumnType("decimal(18,4)");
        builder.Property(l => l.ScalesWithSize).HasDefaultValue(true).HasSentinel(true);
        builder.Property(l => l.Note).HasMaxLength(200);
        builder.Property(l => l.CreatedBy).HasMaxLength(450);
        builder.Property(l => l.UpdatedBy).HasMaxLength(450);
        builder.HasOne(l => l.Product).WithMany(p => p.RecipeLines).HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(l => l.Item).WithMany().HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.ProductId, l.ItemId }).IsUnique();
        builder.HasIndex(l => l.ItemId);
        builder.ToTable(t => t.HasCheckConstraint("CK_RecipeLines_Quantity", "[Quantity] > 0"));
    }
}

public class ProductSizeRecipeOverrideConfiguration : IEntityTypeConfiguration<ProductSizeRecipeOverride>
{
    public void Configure(EntityTypeBuilder<ProductSizeRecipeOverride> builder)
    {
        builder.ToTable("ProductSizeRecipeOverrides");
        builder.Property(o => o.Quantity).HasColumnType("decimal(18,4)");
        builder.HasOne(o => o.Size).WithMany(s => s.Overrides).HasForeignKey(o => o.SizeId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(o => o.Item).WithMany().HasForeignKey(o => o.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.SizeId, o.ItemId }).IsUnique();
        builder.HasIndex(o => o.ItemId);
        builder.ToTable(t => t.HasCheckConstraint("CK_ProductSizeRecipeOverrides_Quantity", "[Quantity] > 0"));
    }
}

public class RecipeVersionConfiguration : IEntityTypeConfiguration<RecipeVersion>
{
    public void Configure(EntityTypeBuilder<RecipeVersion> builder)
    {
        builder.ToTable("RecipeVersions");
        builder.Property(v => v.UserId).IsRequired().HasMaxLength(450);
        builder.Property(v => v.SnapshotJson).IsRequired();
        builder.HasOne(v => v.Product).WithMany().HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(v => new { v.ProductId, v.ChangedAt });
    }
}

public class MenuBranchProductConfiguration : IEntityTypeConfiguration<MenuBranchProduct>
{
    public void Configure(EntityTypeBuilder<MenuBranchProduct> builder)
    {
        builder.ToTable("MenuBranchProducts");
        builder.Property(m => m.IsAvailable).HasDefaultValue(true).HasSentinel(true);
        builder.Property(m => m.UpdatedBy).HasMaxLength(450);
        builder.HasOne(m => m.Branch).WithMany().HasForeignKey(m => m.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Product).WithMany().HasForeignKey(m => m.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => new { m.BranchId, m.ProductId }).IsUnique();
        builder.HasIndex(m => m.ProductId);
    }
}

public class MenuBranchProductSizeConfiguration : IEntityTypeConfiguration<MenuBranchProductSize>
{
    public void Configure(EntityTypeBuilder<MenuBranchProductSize> builder)
    {
        builder.ToTable("MenuBranchProductSizes");
        builder.Property(m => m.PriceOverride).HasColumnType("decimal(18,2)");
        builder.Property(m => m.UpdatedBy).HasMaxLength(450);
        builder.HasOne(m => m.Branch).WithMany().HasForeignKey(m => m.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Size).WithMany().HasForeignKey(m => m.SizeId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => new { m.BranchId, m.SizeId }).IsUnique();
        builder.HasIndex(m => m.SizeId);
    }
}

public class ItemCostHistoryConfiguration : IEntityTypeConfiguration<ItemCostHistory>
{
    public void Configure(EntityTypeBuilder<ItemCostHistory> builder)
    {
        builder.ToTable("ItemCostHistories");
        builder.Property(h => h.OldCost).HasColumnType("decimal(18,4)");
        builder.Property(h => h.NewCost).HasColumnType("decimal(18,4)");
        builder.Property(h => h.UserId).IsRequired().HasMaxLength(450);
        builder.HasOne(h => h.Item).WithMany().HasForeignKey(h => h.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(h => new { h.ItemId, h.ChangedAt });
    }
}
