using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCountQuestionType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MaxDeduction",
                table: "AuditQuestions",
                type: "decimal(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PointsPerUnit",
                table: "AuditQuestions",
                type: "decimal(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuestionType",
                table: "AuditQuestions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "YesNo");

            migrationBuilder.AddColumn<int>(
                name: "CountValue",
                table: "AuditAnswers",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxDeduction",
                table: "AuditQuestions");

            migrationBuilder.DropColumn(
                name: "PointsPerUnit",
                table: "AuditQuestions");

            migrationBuilder.DropColumn(
                name: "QuestionType",
                table: "AuditQuestions");

            migrationBuilder.DropColumn(
                name: "CountValue",
                table: "AuditAnswers");
        }
    }
}
