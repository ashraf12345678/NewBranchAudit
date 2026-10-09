using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSlaComplianceTarget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SlaComplianceTargetPercent",
                table: "MaintenanceSettings",
                type: "int",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "MaintenanceSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "SlaComplianceTargetPercent",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SlaComplianceTargetPercent",
                table: "MaintenanceSettings");
        }
    }
}
