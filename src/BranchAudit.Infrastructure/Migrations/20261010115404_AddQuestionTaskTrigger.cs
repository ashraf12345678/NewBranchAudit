using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddQuestionTaskTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SourceAuditAnswerId",
                table: "WorkTasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsTaskTrigger",
                table: "AuditQuestions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_SourceAuditAnswerId",
                table: "WorkTasks",
                column: "SourceAuditAnswerId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_AuditAnswers_SourceAuditAnswerId",
                table: "WorkTasks",
                column: "SourceAuditAnswerId",
                principalTable: "AuditAnswers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_AuditAnswers_SourceAuditAnswerId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_SourceAuditAnswerId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "SourceAuditAnswerId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "IsTaskTrigger",
                table: "AuditQuestions");
        }
    }
}
