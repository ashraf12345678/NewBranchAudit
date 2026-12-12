using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailySalesEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ApprovedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UnlockedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UnlockedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailySalesEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DailySalesEntries_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SalesApps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Color = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SettlementCycle = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Weekly"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesApps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesPaymentMethodSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Cash"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesPaymentMethodSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesShiftEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DailySalesEntryId = table.Column<int>(type: "int", nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Morning"),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Open"),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Manual"),
                    CashierUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Gross = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Tax = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Orders = table.Column<int>(type: "int", nullable: false),
                    Discounts = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    VoidCount = table.Column<int>(type: "int", nullable: false),
                    VoidAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReturnedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ReturnedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReturnNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesShiftEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesShiftEntries_DailySalesEntries_DailySalesEntryId",
                        column: x => x.DailySalesEntryId,
                        principalTable: "DailySalesEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SalesAppCommissionRates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesAppId = table.Column<int>(type: "int", nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesAppCommissionRates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesAppCommissionRates_SalesApps_SalesAppId",
                        column: x => x.SalesAppId,
                        principalTable: "SalesApps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DailySalesAppLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesShiftEntryId = table.Column<int>(type: "int", nullable: false),
                    SalesAppId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Orders = table.Column<int>(type: "int", nullable: false),
                    CommissionRate = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    CommissionAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailySalesAppLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DailySalesAppLines_SalesApps_SalesAppId",
                        column: x => x.SalesAppId,
                        principalTable: "SalesApps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DailySalesAppLines_SalesShiftEntries_SalesShiftEntryId",
                        column: x => x.SalesShiftEntryId,
                        principalTable: "SalesShiftEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DailySalesChannelLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesShiftEntryId = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, defaultValue: "DineIn"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Orders = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailySalesChannelLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DailySalesChannelLines_SalesShiftEntries_SalesShiftEntryId",
                        column: x => x.SalesShiftEntryId,
                        principalTable: "SalesShiftEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DailySalesPaymentLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesShiftEntryId = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Cash"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Orders = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailySalesPaymentLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DailySalesPaymentLines_SalesShiftEntries_SalesShiftEntryId",
                        column: x => x.SalesShiftEntryId,
                        principalTable: "SalesShiftEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SalesAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SalesShiftEntryId = table.Column<int>(type: "int", nullable: false),
                    FilePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalesAttachments_SalesShiftEntries_SalesShiftEntryId",
                        column: x => x.SalesShiftEntryId,
                        principalTable: "SalesShiftEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "SalesApps",
                columns: new[] { "Id", "Color", "CreatedAt", "CreatedBy", "IsActive", "NameAr", "NameEn", "SortOrder", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 1, "orange", new DateTime(2026, 10, 21, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "طلبات", "Talabat", 1, null, null });

            migrationBuilder.InsertData(
                table: "SalesApps",
                columns: new[] { "Id", "Color", "CreatedAt", "CreatedBy", "IsActive", "NameAr", "NameEn", "SettlementCycle", "SortOrder", "UpdatedAt", "UpdatedBy" },
                values: new object[,]
                {
                    { 2, "purple", new DateTime(2026, 10, 21, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "المنيوس", "Elmenus", "BiWeekly", 2, null, null },
                    { 3, "teal", new DateTime(2026, 10, 21, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "مرسول", "Mrsool", "Monthly", 3, null, null }
                });

            migrationBuilder.InsertData(
                table: "SalesPaymentMethodSettings",
                columns: new[] { "Id", "IsActive" },
                values: new object[] { 1, true });

            migrationBuilder.InsertData(
                table: "SalesPaymentMethodSettings",
                columns: new[] { "Id", "IsActive", "Method" },
                values: new object[,]
                {
                    { 2, true, "Card" },
                    { 3, true, "InstaPay" },
                    { 4, true, "Wallet" },
                    { 5, true, "ViaApp" }
                });

            migrationBuilder.InsertData(
                table: "SalesAppCommissionRates",
                columns: new[] { "Id", "CreatedAt", "CreatedBy", "EffectiveFrom", "Rate", "SalesAppId", "UpdatedAt", "UpdatedBy" },
                values: new object[,]
                {
                    { 1, new DateTime(2026, 10, 21, 0, 0, 0, 0, DateTimeKind.Utc), null, new DateOnly(2020, 1, 1), 18m, 1, null, null },
                    { 2, new DateTime(2026, 10, 21, 0, 0, 0, 0, DateTimeKind.Utc), null, new DateOnly(2020, 1, 1), 15m, 2, null, null },
                    { 3, new DateTime(2026, 10, 21, 0, 0, 0, 0, DateTimeKind.Utc), null, new DateOnly(2020, 1, 1), 12m, 3, null, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_DailySalesAppLines_SalesAppId",
                table: "DailySalesAppLines",
                column: "SalesAppId");

            migrationBuilder.CreateIndex(
                name: "IX_DailySalesAppLines_SalesShiftEntryId_SalesAppId",
                table: "DailySalesAppLines",
                columns: new[] { "SalesShiftEntryId", "SalesAppId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DailySalesChannelLines_SalesShiftEntryId_Channel",
                table: "DailySalesChannelLines",
                columns: new[] { "SalesShiftEntryId", "Channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DailySalesEntries_BranchId_BusinessDate",
                table: "DailySalesEntries",
                columns: new[] { "BranchId", "BusinessDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DailySalesEntries_BusinessDate",
                table: "DailySalesEntries",
                column: "BusinessDate");

            migrationBuilder.CreateIndex(
                name: "IX_DailySalesPaymentLines_SalesShiftEntryId_Method",
                table: "DailySalesPaymentLines",
                columns: new[] { "SalesShiftEntryId", "Method" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesAppCommissionRates_SalesAppId_EffectiveFrom",
                table: "SalesAppCommissionRates",
                columns: new[] { "SalesAppId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesApps_NameAr",
                table: "SalesApps",
                column: "NameAr",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesAttachments_SalesShiftEntryId",
                table: "SalesAttachments",
                column: "SalesShiftEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesPaymentMethodSettings_Method",
                table: "SalesPaymentMethodSettings",
                column: "Method",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesShiftEntries_CashierUserId",
                table: "SalesShiftEntries",
                column: "CashierUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesShiftEntries_DailySalesEntryId_Shift",
                table: "SalesShiftEntries",
                columns: new[] { "DailySalesEntryId", "Shift" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailySalesAppLines");

            migrationBuilder.DropTable(
                name: "DailySalesChannelLines");

            migrationBuilder.DropTable(
                name: "DailySalesPaymentLines");

            migrationBuilder.DropTable(
                name: "SalesAppCommissionRates");

            migrationBuilder.DropTable(
                name: "SalesAttachments");

            migrationBuilder.DropTable(
                name: "SalesPaymentMethodSettings");

            migrationBuilder.DropTable(
                name: "SalesApps");

            migrationBuilder.DropTable(
                name: "SalesShiftEntries");

            migrationBuilder.DropTable(
                name: "DailySalesEntries");
        }
    }
}
