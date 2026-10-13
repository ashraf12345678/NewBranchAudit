using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1 — migration AddCoffeeCalibration.
// Conventions: enums as strings with the zero value as an explicit default (rule 5), grams decimal(8,2),
// °C decimal(5,1), ratio decimal(6,2), water TDS decimal(7,1). Seeds = the recipes of the old Google Sheet.

internal static class CoffeeCalibrationSeed
{
    /// <summary>Fixed timestamp for HasData rows (seed data must be constant).</summary>
    public static readonly DateTime At = new(2026, 10, 13, 0, 0, 0, DateTimeKind.Utc);
}

public class CoffeeBeanConfiguration : IEntityTypeConfiguration<CoffeeBean>
{
    public void Configure(EntityTypeBuilder<CoffeeBean> builder)
    {
        builder.ToTable("CoffeeBeans");
        builder.Property(b => b.NameAr).IsRequired().HasMaxLength(100);
        builder.Property(b => b.NameEn).IsRequired().HasMaxLength(100);
        builder.Property(b => b.CreatedBy).HasMaxLength(450);
        builder.Property(b => b.UpdatedBy).HasMaxLength(450);
        builder.HasIndex(b => b.NameAr).IsUnique();

        builder.HasData(
            new CoffeeBean { Id = 1, NameAr = "كولومبي", NameEn = "Colombian", IsActive = true, CreatedAt = CoffeeCalibrationSeed.At },
            new CoffeeBean { Id = 2, NameAr = "بليند", NameEn = "House Blend", IsActive = true, CreatedAt = CoffeeCalibrationSeed.At },
            new CoffeeBean { Id = 3, NameAr = "كيني", NameEn = "Kenyan", IsActive = true, CreatedAt = CoffeeCalibrationSeed.At },
            new CoffeeBean { Id = 4, NameAr = "إثيوبي", NameEn = "Ethiopian", IsActive = true, CreatedAt = CoffeeCalibrationSeed.At });
    }
}

public class CoffeeRecipeConfiguration : IEntityTypeConfiguration<CoffeeRecipe>
{
    public void Configure(EntityTypeBuilder<CoffeeRecipe> builder)
    {
        builder.ToTable("CoffeeRecipes");
        builder.Property(r => r.Category).HasConversion<string>().HasMaxLength(20).HasDefaultValue(CoffeeCategory.Espresso);
        builder.Property(r => r.Method).HasConversion<string>().HasMaxLength(20).HasDefaultValue(BrewMethod.Espresso);
        builder.Property(r => r.DoseGrams).HasColumnType("decimal(8,2)");
        builder.Property(r => r.YieldGrams).HasColumnType("decimal(8,2)");
        builder.Property(r => r.TargetRatio).HasColumnType("decimal(6,2)");
        builder.Property(r => r.WaterTempC).HasColumnType("decimal(5,1)");
        builder.Property(r => r.GrindSetting).IsRequired().HasMaxLength(50);
        builder.Property(r => r.DoseToleranceGrams).HasColumnType("decimal(6,2)");
        builder.Property(r => r.YieldToleranceGrams).HasColumnType("decimal(6,2)");
        builder.Property(r => r.TempToleranceC).HasColumnType("decimal(5,1)");
        builder.Property(r => r.CreatedBy).HasMaxLength(450);
        builder.Property(r => r.UpdatedBy).HasMaxLength(450);

        builder.HasOne(r => r.Bean).WithMany().HasForeignKey(r => r.CoffeeBeanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.CoffeeBeanId, r.Method });

        // Exactly the old sheet; time range and rest window left empty (recorded, not judged).
        builder.HasData(
            Recipe(1, 1, CoffeeCategory.Espresso, BrewMethod.Espresso, 18.0m, 36.0m, 2.0m, 93m, "1.5", 2.0m),
            Recipe(2, 2, CoffeeCategory.Espresso, BrewMethod.Espresso, 18.5m, 40.0m, 2.2m, 92m, "1.8", 2.0m),
            Recipe(3, 3, CoffeeCategory.Espresso, BrewMethod.Espresso, 18.0m, 38.0m, 2.1m, 93m, "1.6", 2.0m),
            Recipe(4, 4, CoffeeCategory.Filter, BrewMethod.V60, 20m, 300m, 15m, 91m, "Medium-Coarse", 10.0m),
            Recipe(5, 1, CoffeeCategory.Filter, BrewMethod.V60, 20m, 300m, 15m, 92m, "Medium", 10.0m),
            Recipe(6, 3, CoffeeCategory.Filter, BrewMethod.Chemex, 22m, 350m, 16m, 92m, "Coarse", 10.0m));
    }

    private static CoffeeRecipe Recipe(int id, int beanId, CoffeeCategory category, BrewMethod method, decimal dose, decimal yield,
        decimal ratio, decimal temp, string grind, decimal yieldTolerance) => new()
    {
        Id = id,
        CoffeeBeanId = beanId,
        Category = category,
        Method = method,
        DoseGrams = dose,
        YieldGrams = yield,
        TargetRatio = ratio,
        WaterTempC = temp,
        GrindSetting = grind,
        DoseToleranceGrams = 0.5m,
        YieldToleranceGrams = yieldTolerance,
        TempToleranceC = 1.0m,
        IsActive = true,
        CreatedAt = CoffeeCalibrationSeed.At
    };
}

public class CalibrationSessionConfiguration : IEntityTypeConfiguration<CalibrationSession>
{
    public void Configure(EntityTypeBuilder<CalibrationSession> builder)
    {
        builder.ToTable("CalibrationSessions");
        builder.Property(s => s.Shift).HasConversion<string>().HasMaxLength(20).HasDefaultValue(CalibrationShift.Morning);
        builder.Property(s => s.BaristaName).IsRequired().HasMaxLength(100);
        builder.Property(s => s.WaterTdsPpm).HasColumnType("decimal(7,1)");
        builder.Property(s => s.CreatedBy).HasMaxLength(450);
        builder.Property(s => s.UpdatedBy).HasMaxLength(450);

        builder.HasOne(s => s.Branch).WithMany().HasForeignKey(s => s.BranchId).OnDelete(DeleteBehavior.Restrict);
        // One session per branch per business day per shift — backs up the server's «الفترة دي اتسجلت» check.
        builder.HasIndex(s => new { s.BranchId, s.BusinessDate, s.Shift }).IsUnique();
        builder.HasIndex(s => s.BusinessDate);
    }
}

public class CalibrationEntryConfiguration : IEntityTypeConfiguration<CalibrationEntry>
{
    public void Configure(EntityTypeBuilder<CalibrationEntry> builder)
    {
        builder.ToTable("CalibrationEntries");
        builder.Property(e => e.WaterTempC).HasColumnType("decimal(5,1)");
        builder.Property(e => e.GrindSize).IsRequired().HasMaxLength(50);
        builder.Property(e => e.DoseGrams).HasColumnType("decimal(8,2)");
        builder.Property(e => e.YieldGrams).HasColumnType("decimal(8,2)");
        builder.Property(e => e.Ratio).HasColumnType("decimal(6,2)");
        builder.Property(e => e.WasteGrams).HasColumnType("decimal(8,2)");
        builder.Property(e => e.SuggestedResult).HasConversion<string>().HasMaxLength(10).HasDefaultValue(CalibrationResult.Pass);
        builder.Property(e => e.Result).HasConversion<string>().HasMaxLength(10).HasDefaultValue(CalibrationResult.Pass);
        builder.Property(e => e.OverrideNote).HasMaxLength(500);
        builder.Property(e => e.OutOfRangeFields).IsRequired().HasMaxLength(200);
        builder.Property(e => e.WarningFields).IsRequired().HasMaxLength(200);

        builder.Property(e => e.TargetCategory).HasConversion<string>().HasMaxLength(20).HasDefaultValue(CoffeeCategory.Espresso);
        builder.Property(e => e.TargetMethod).HasConversion<string>().HasMaxLength(20).HasDefaultValue(BrewMethod.Espresso);
        builder.Property(e => e.TargetDoseGrams).HasColumnType("decimal(8,2)");
        builder.Property(e => e.TargetYieldGrams).HasColumnType("decimal(8,2)");
        builder.Property(e => e.TargetRatio).HasColumnType("decimal(6,2)");
        builder.Property(e => e.TargetWaterTempC).HasColumnType("decimal(5,1)");
        builder.Property(e => e.TargetGrindSetting).IsRequired().HasMaxLength(50);
        builder.Property(e => e.DoseToleranceGrams).HasColumnType("decimal(6,2)");
        builder.Property(e => e.YieldToleranceGrams).HasColumnType("decimal(6,2)");
        builder.Property(e => e.TempToleranceC).HasColumnType("decimal(5,1)");
        builder.Property(e => e.CreatedBy).HasMaxLength(450);
        builder.Property(e => e.UpdatedBy).HasMaxLength(450);

        builder.HasOne(e => e.Session).WithMany(s => s.Entries).HasForeignKey(e => e.CalibrationSessionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.Recipe).WithMany().HasForeignKey(e => e.CoffeeRecipeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.CalibrationSessionId, e.CoffeeRecipeId }).IsUnique();
    }
}
