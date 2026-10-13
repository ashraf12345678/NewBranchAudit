using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCoffeeCalibration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CalibrationSessions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Morning"),
                    BaristaName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    WaterTdsPpm = table.Column<decimal>(type: "decimal(7,1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalibrationSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CalibrationSessions_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoffeeBeans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoffeeBeans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoffeeRecipes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CoffeeBeanId = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Espresso"),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Espresso"),
                    DoseGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    YieldGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    TargetRatio = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    WaterTempC = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    GrindSetting = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MinTimeSeconds = table.Column<int>(type: "int", nullable: true),
                    MaxTimeSeconds = table.Column<int>(type: "int", nullable: true),
                    DoseToleranceGrams = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    YieldToleranceGrams = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    TempToleranceC = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    MinRestDays = table.Column<int>(type: "int", nullable: true),
                    MaxRestDays = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoffeeRecipes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoffeeRecipes_CoffeeBeans_CoffeeBeanId",
                        column: x => x.CoffeeBeanId,
                        principalTable: "CoffeeBeans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CalibrationEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CalibrationSessionId = table.Column<int>(type: "int", nullable: false),
                    CoffeeRecipeId = table.Column<int>(type: "int", nullable: false),
                    RoastDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RoastAgeDays = table.Column<int>(type: "int", nullable: false),
                    WaterTempC = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    GrindSize = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DoseGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    TimeSeconds = table.Column<int>(type: "int", nullable: false),
                    YieldGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    Ratio = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    WasteGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    SuggestedResult = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, defaultValue: "Pass"),
                    Result = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, defaultValue: "Pass"),
                    ResultOverridden = table.Column<bool>(type: "bit", nullable: false),
                    OverrideNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    OutOfRangeFields = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    WarningFields = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TargetCategory = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Espresso"),
                    TargetMethod = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Espresso"),
                    TargetDoseGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    TargetYieldGrams = table.Column<decimal>(type: "decimal(8,2)", nullable: false),
                    TargetRatio = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    TargetWaterTempC = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    TargetGrindSetting = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DoseToleranceGrams = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    YieldToleranceGrams = table.Column<decimal>(type: "decimal(6,2)", nullable: false),
                    TempToleranceC = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    TargetMinTimeSeconds = table.Column<int>(type: "int", nullable: true),
                    TargetMaxTimeSeconds = table.Column<int>(type: "int", nullable: true),
                    TargetMinRestDays = table.Column<int>(type: "int", nullable: true),
                    TargetMaxRestDays = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalibrationEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CalibrationEntries_CalibrationSessions_CalibrationSessionId",
                        column: x => x.CalibrationSessionId,
                        principalTable: "CalibrationSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CalibrationEntries_CoffeeRecipes_CoffeeRecipeId",
                        column: x => x.CoffeeRecipeId,
                        principalTable: "CoffeeRecipes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "CoffeeBeans",
                columns: new[] { "Id", "CreatedAt", "CreatedBy", "IsActive", "NameAr", "NameEn", "UpdatedAt", "UpdatedBy" },
                values: new object[,]
                {
                    { 1, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "كولومبي", "Colombian", null, null },
                    { 2, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "بليند", "House Blend", null, null },
                    { 3, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "كيني", "Kenyan", null, null },
                    { 4, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "إثيوبي", "Ethiopian", null, null }
                });

            migrationBuilder.InsertData(
                table: "CoffeeRecipes",
                columns: new[] { "Id", "CoffeeBeanId", "CreatedAt", "CreatedBy", "DoseGrams", "DoseToleranceGrams", "GrindSetting", "IsActive", "MaxRestDays", "MaxTimeSeconds", "MinRestDays", "MinTimeSeconds", "TargetRatio", "TempToleranceC", "UpdatedAt", "UpdatedBy", "WaterTempC", "YieldGrams", "YieldToleranceGrams" },
                values: new object[,]
                {
                    { 1, 1, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, 18.0m, 0.5m, "1.5", true, null, null, null, null, 2.0m, 1.0m, null, null, 93m, 36.0m, 2.0m },
                    { 2, 2, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, 18.5m, 0.5m, "1.8", true, null, null, null, null, 2.2m, 1.0m, null, null, 92m, 40.0m, 2.0m },
                    { 3, 3, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, 18.0m, 0.5m, "1.6", true, null, null, null, null, 2.1m, 1.0m, null, null, 93m, 38.0m, 2.0m }
                });

            migrationBuilder.InsertData(
                table: "CoffeeRecipes",
                columns: new[] { "Id", "Category", "CoffeeBeanId", "CreatedAt", "CreatedBy", "DoseGrams", "DoseToleranceGrams", "GrindSetting", "IsActive", "MaxRestDays", "MaxTimeSeconds", "Method", "MinRestDays", "MinTimeSeconds", "TargetRatio", "TempToleranceC", "UpdatedAt", "UpdatedBy", "WaterTempC", "YieldGrams", "YieldToleranceGrams" },
                values: new object[,]
                {
                    { 4, "Filter", 4, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, 20m, 0.5m, "Medium-Coarse", true, null, null, "V60", null, null, 15m, 1.0m, null, null, 91m, 300m, 10.0m },
                    { 5, "Filter", 1, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, 20m, 0.5m, "Medium", true, null, null, "V60", null, null, 15m, 1.0m, null, null, 92m, 300m, 10.0m },
                    { 6, "Filter", 3, new DateTime(2026, 10, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, 22m, 0.5m, "Coarse", true, null, null, "Chemex", null, null, 16m, 1.0m, null, null, 92m, 350m, 10.0m }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CalibrationEntries_CalibrationSessionId_CoffeeRecipeId",
                table: "CalibrationEntries",
                columns: new[] { "CalibrationSessionId", "CoffeeRecipeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CalibrationEntries_CoffeeRecipeId",
                table: "CalibrationEntries",
                column: "CoffeeRecipeId");

            migrationBuilder.CreateIndex(
                name: "IX_CalibrationSessions_BranchId_BusinessDate_Shift",
                table: "CalibrationSessions",
                columns: new[] { "BranchId", "BusinessDate", "Shift" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CalibrationSessions_BusinessDate",
                table: "CalibrationSessions",
                column: "BusinessDate");

            migrationBuilder.CreateIndex(
                name: "IX_CoffeeBeans_NameAr",
                table: "CoffeeBeans",
                column: "NameAr",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoffeeRecipes_CoffeeBeanId_Method",
                table: "CoffeeRecipes",
                columns: new[] { "CoffeeBeanId", "Method" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CalibrationEntries");

            migrationBuilder.DropTable(
                name: "CalibrationSessions");

            migrationBuilder.DropTable(
                name: "CoffeeRecipes");

            migrationBuilder.DropTable(
                name: "CoffeeBeans");
        }
    }
}
