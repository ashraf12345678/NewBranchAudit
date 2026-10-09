using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketTypeMaintenanceFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsMaintenance",
                table: "TicketTypes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_TicketTypes_OneMaintenance",
                table: "TicketTypes",
                column: "IsMaintenance",
                unique: true,
                filter: "[IsMaintenance] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TicketTypes_OneMaintenance",
                table: "TicketTypes");

            migrationBuilder.DropColumn(
                name: "IsMaintenance",
                table: "TicketTypes");
        }
    }
}
