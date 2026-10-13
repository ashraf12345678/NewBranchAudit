using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ColumnId",
                table: "WorkTasks",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TaskColumns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Pending"),
                    Position = table.Column<double>(type: "float", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskColumns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaskColumns_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_ColumnId",
                table: "WorkTasks",
                column: "ColumnId");

            migrationBuilder.CreateIndex(
                name: "IX_TaskColumns_UserId_IsActive_Position",
                table: "TaskColumns",
                columns: new[] { "UserId", "IsActive", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_TaskColumns_UserId_Kind",
                table: "TaskColumns",
                columns: new[] { "UserId", "Kind" },
                unique: true,
                filter: "[Name] IS NULL AND [IsActive] = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_TaskColumns_ColumnId",
                table: "WorkTasks",
                column: "ColumnId",
                principalTable: "TaskColumns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_TaskColumns_ColumnId",
                table: "WorkTasks");

            migrationBuilder.DropTable(
                name: "TaskColumns");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_ColumnId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "ColumnId",
                table: "WorkTasks");
        }
    }
}
