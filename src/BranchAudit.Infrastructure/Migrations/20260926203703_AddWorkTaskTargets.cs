using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkTaskTargets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BatchId",
                table: "WorkTasks",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "WorkTasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Target",
                table: "WorkTasks",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Person");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_BatchId",
                table: "WorkTasks",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_BranchId",
                table: "WorkTasks",
                column: "BranchId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_Branches_BranchId",
                table: "WorkTasks",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_Branches_BranchId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_BatchId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_BranchId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "BatchId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "Target",
                table: "WorkTasks");
        }
    }
}
