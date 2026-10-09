using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVisitGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "VisitGroupId",
                table: "Visits",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "VisitGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: false),
                    ScheduledDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    RecurrenceType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "None"),
                    RecurrenceGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecurrenceEndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "InProgress"),
                    CombinedScore = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    IsPartial = table.Column<bool>(type: "bit", nullable: false),
                    ResultVisitDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClosedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RescheduledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RescheduledByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelledByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisitGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VisitGroups_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Visits_VisitGroupId",
                table: "Visits",
                column: "VisitGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_VisitGroups_BranchId_ScheduledDate",
                table: "VisitGroups",
                columns: new[] { "BranchId", "ScheduledDate" });

            migrationBuilder.CreateIndex(
                name: "IX_VisitGroups_RecurrenceGroupId",
                table: "VisitGroups",
                column: "RecurrenceGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_VisitGroups_Status",
                table: "VisitGroups",
                column: "Status");

            migrationBuilder.AddForeignKey(
                name: "FK_Visits_VisitGroups_VisitGroupId",
                table: "Visits",
                column: "VisitGroupId",
                principalTable: "VisitGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Visits_VisitGroups_VisitGroupId",
                table: "Visits");

            migrationBuilder.DropTable(
                name: "VisitGroups");

            migrationBuilder.DropIndex(
                name: "IX_Visits_VisitGroupId",
                table: "Visits");

            migrationBuilder.DropColumn(
                name: "VisitGroupId",
                table: "Visits");
        }
    }
}
