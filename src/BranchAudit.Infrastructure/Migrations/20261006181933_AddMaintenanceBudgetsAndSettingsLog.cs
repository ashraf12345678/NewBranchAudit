using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMaintenanceBudgetsAndSettingsLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RepairTimeTargetHours",
                table: "MaintenanceSettings",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MaintenanceBudgets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceBudgets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MaintenanceSettingsChangeLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Field = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    OldValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NewValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ChangedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceSettingsChangeLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaintenanceSettingsChangeLogs_AspNetUsers_ChangedById",
                        column: x => x.ChangedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.UpdateData(
                table: "MaintenanceSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "RepairTimeTargetHours",
                value: null);

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceBudgets_Year_Month",
                table: "MaintenanceBudgets",
                columns: new[] { "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceSettingsChangeLogs_ChangedAt",
                table: "MaintenanceSettingsChangeLogs",
                column: "ChangedAt");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceSettingsChangeLogs_ChangedById",
                table: "MaintenanceSettingsChangeLogs",
                column: "ChangedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaintenanceBudgets");

            migrationBuilder.DropTable(
                name: "MaintenanceSettingsChangeLogs");

            migrationBuilder.DropColumn(
                name: "RepairTimeTargetHours",
                table: "MaintenanceSettings");
        }
    }
}
