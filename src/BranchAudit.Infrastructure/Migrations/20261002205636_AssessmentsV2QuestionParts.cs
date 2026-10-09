using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <summary>
    /// 2026-10-02 — Employee Assessments v2 (docs/design/assessments/PROMPT-v2-question-types.md):
    /// question = stem + parts (+ rubric), exam sections + result bands, attempt snapshots of all of it,
    /// attempt statuses / points / manual grading.
    ///
    /// Up() was scaffolded by EF and then REORDERED BY HAND, with data-conversion SQL in between,
    /// because v1 data exists (AddAssessments is applied): the scaffold "renamed" AssessmentOptions.QuestionId
    /// to PartId (and AttemptQuestionId to AttemptPartId) without remapping the values, and dropped
    /// Text/TextSnapshot instead of renaming them. Conversion (spec: "map an existing question + its
    /// options to ONE part of the matching type, Points = 1"):
    ///   • every question → one part (its v1 Type, Points 1, no label/prompt); options re-pointed to it;
    ///     Text → Stem; SkillType Concept; Points 1;
    ///   • every exam → one section «القسم 1» holding its fixed picks or rules (whichever its v1 Source
    ///     used; rules draw 1-point questions) + two bands from its pass mark: «ناجح» (pass–100) and
    ///     «لم يجتز» (0–pass−1), neither requiring a retake (v1 created no training tasks);
    ///   • every attempt → one snapshot section; each attempt question → one snapshot part (Points 1,
    ///     AwardedPoints 1/0 from IsAnsweredCorrectly); options re-pointed; Status from SubmittedAt /
    ///     ResultReleasedAt; points = correct / total; band «ناجح» / «لم يجتز».
    /// Down() reverses the schema and maps the first part back onto its question; parts beyond the
    /// first, rubric, sections and bands are lost.
    /// </summary>
    public partial class AssessmentsV2QuestionParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ------------------------------------------------------------ 1. new tables
            migrationBuilder.CreateTable(
                name: "AssessmentQuestionParts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuestionId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    Prompt = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    PromptEn = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, defaultValue: "SingleChoice"),
                    Points = table.Column<decimal>(type: "decimal(6,1)", nullable: false),
                    IsRedLine = table.Column<bool>(type: "bit", nullable: false),
                    NumericAnswer = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    NumericTolerance = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    UnitEn = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ModelAnswer = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    ModelAnswerEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    MaxChars = table.Column<int>(type: "int", nullable: false, defaultValue: 3000),
                    ChoicePoints = table.Column<decimal>(type: "decimal(6,1)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentQuestionParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentQuestionParts_AssessmentQuestions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "AssessmentQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentRubricItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PartId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    TextEn = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Points = table.Column<decimal>(type: "decimal(6,1)", nullable: false),
                    ModelAnswer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ModelAnswerEn = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentRubricItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentRubricItems_AssessmentQuestionParts_PartId",
                        column: x => x.PartId,
                        principalTable: "AssessmentQuestionParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentSections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssessmentId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PassPercent = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentSections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentSections_Assessments_AssessmentId",
                        column: x => x.AssessmentId,
                        principalTable: "Assessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentResultBands",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssessmentId = table.Column<int>(type: "int", nullable: false),
                    MinPercent = table.Column<int>(type: "int", nullable: false),
                    MaxPercent = table.Column<int>(type: "int", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LabelEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Tone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Success"),
                    RequiresRetake = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentResultBands", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentResultBands_Assessments_AssessmentId",
                        column: x => x.AssessmentId,
                        principalTable: "Assessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentAttemptSections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttemptId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    NameSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameEnSnapshot = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PassPercent = table.Column<int>(type: "int", nullable: true),
                    MaxPoints = table.Column<decimal>(type: "decimal(7,1)", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(7,1)", nullable: true),
                    RedLineFailed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentAttemptSections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentAttemptSections_AssessmentAttempts_AttemptId",
                        column: x => x.AttemptId,
                        principalTable: "AssessmentAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentAttemptParts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttemptQuestionId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    PromptSnapshot = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    PromptEnSnapshot = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, defaultValue: "SingleChoice"),
                    Points = table.Column<decimal>(type: "decimal(6,1)", nullable: false),
                    IsRedLine = table.Column<bool>(type: "bit", nullable: false),
                    NumericAnswer = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    NumericTolerance = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    UnitEn = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ModelAnswer = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    ModelAnswerEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    MaxChars = table.Column<int>(type: "int", nullable: false, defaultValue: 3000),
                    ChoicePoints = table.Column<decimal>(type: "decimal(6,1)", nullable: true),
                    NumericValue = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    WrittenText = table.Column<string>(type: "nvarchar(max)", maxLength: 10000, nullable: true),
                    AwardedPoints = table.Column<decimal>(type: "decimal(6,1)", nullable: true),
                    ChoiceAwardedPoints = table.Column<decimal>(type: "decimal(6,1)", nullable: true),
                    AutoGraded = table.Column<bool>(type: "bit", nullable: false),
                    RedLineFailed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentAttemptParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentAttemptParts_AssessmentAttemptQuestions_AttemptQuestionId",
                        column: x => x.AttemptQuestionId,
                        principalTable: "AssessmentAttemptQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentAttemptRubricItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttemptPartId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    TextSnapshot = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    TextEnSnapshot = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Points = table.Column<decimal>(type: "decimal(6,1)", nullable: false),
                    ModelAnswer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ModelAnswerEn = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    AwardedPoints = table.Column<decimal>(type: "decimal(6,1)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentAttemptRubricItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentAttemptRubricItems_AssessmentAttemptParts_AttemptPartId",
                        column: x => x.AttemptPartId,
                        principalTable: "AssessmentAttemptParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // ------------------------------------------------------------ 2. renames + new columns on existing tables
            migrationBuilder.RenameColumn(name: "Text", table: "AssessmentQuestions", newName: "Stem");
            migrationBuilder.RenameColumn(name: "TextEn", table: "AssessmentQuestions", newName: "StemEn");
            migrationBuilder.AlterColumn<string>(
                name: "Stem", table: "AssessmentQuestions", type: "nvarchar(4000)", maxLength: 4000, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(1000)", oldMaxLength: 1000);
            migrationBuilder.AlterColumn<string>(
                name: "StemEn", table: "AssessmentQuestions", type: "nvarchar(4000)", maxLength: 4000, nullable: true,
                oldClrType: typeof(string), oldType: "nvarchar(1000)", oldMaxLength: 1000, oldNullable: true);
            migrationBuilder.AddColumn<decimal>(
                name: "Points", table: "AssessmentQuestions", type: "decimal(6,1)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<string>(
                name: "SkillType", table: "AssessmentQuestions", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Concept");

            migrationBuilder.RenameColumn(name: "TextSnapshot", table: "AssessmentAttemptQuestions", newName: "StemSnapshot");
            migrationBuilder.RenameColumn(name: "TextEnSnapshot", table: "AssessmentAttemptQuestions", newName: "StemEnSnapshot");
            migrationBuilder.AlterColumn<string>(
                name: "StemSnapshot", table: "AssessmentAttemptQuestions", type: "nvarchar(4000)", maxLength: 4000, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(1000)", oldMaxLength: 1000);
            migrationBuilder.AlterColumn<string>(
                name: "StemEnSnapshot", table: "AssessmentAttemptQuestions", type: "nvarchar(4000)", maxLength: 4000, nullable: true,
                oldClrType: typeof(string), oldType: "nvarchar(1000)", oldMaxLength: 1000, oldNullable: true);
            migrationBuilder.AddColumn<int>(
                name: "AttemptSectionId", table: "AssessmentAttemptQuestions", type: "int", nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<decimal>(
                name: "AwardedPoints", table: "AssessmentAttemptQuestions", type: "decimal(6,1)", nullable: true);
            migrationBuilder.AddColumn<decimal>(
                name: "Points", table: "AssessmentAttemptQuestions", type: "decimal(6,1)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<string>(
                name: "SkillType", table: "AssessmentAttemptQuestions", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Concept");

            migrationBuilder.AddColumn<int>(
                name: "SectionId", table: "AssessmentFixedQuestions", type: "int", nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<int>(
                name: "SectionId", table: "AssessmentCategoryRules", type: "int", nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<decimal>(
                name: "QuestionPoints", table: "AssessmentCategoryRules", type: "decimal(6,1)", nullable: false, defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Status", table: "AssessmentAttempts", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "InProgress");
            migrationBuilder.AddColumn<decimal>(
                name: "TotalPoints", table: "AssessmentAttempts", type: "decimal(7,1)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "MaxPoints", table: "AssessmentAttempts", type: "decimal(7,1)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<bool>(
                name: "RedLineFailed", table: "AssessmentAttempts", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(
                name: "BandLabel", table: "AssessmentAttempts", type: "nvarchar(100)", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "BandLabelEn", table: "AssessmentAttempts", type: "nvarchar(100)", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "BandTone", table: "AssessmentAttempts", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Success");
            migrationBuilder.AddColumn<bool>(
                name: "BandRequiresRetake", table: "AssessmentAttempts", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(
                name: "GraderComment", table: "AssessmentAttempts", type: "nvarchar(2000)", maxLength: 2000, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "GradedByUserId", table: "AssessmentAttempts", type: "nvarchar(450)", maxLength: 450, nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "GradedAt", table: "AssessmentAttempts", type: "datetime2", nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "TrainingTaskId", table: "AssessmentAttempts", type: "int", nullable: true);

            // ------------------------------------------------------------ 3. data conversion (v1 → v2)
            // 3a. bank: one part per question (v1 Type, 1 point); options move from the question to that part.
            migrationBuilder.Sql(@"
INSERT INTO [AssessmentQuestionParts] ([QuestionId], [Order], [Type], [Points], [IsRedLine], [NumericTolerance], [MaxChars], [CreatedAt])
SELECT q.[Id], 0, q.[Type], 1, 0, 0, 3000, SYSUTCDATETIME() FROM [AssessmentQuestions] q;
UPDATE [AssessmentQuestions] SET [Points] = 1;");

            migrationBuilder.DropForeignKey(
                name: "FK_AssessmentOptions_AssessmentQuestions_QuestionId",
                table: "AssessmentOptions");
            migrationBuilder.RenameColumn(name: "QuestionId", table: "AssessmentOptions", newName: "PartId");
            migrationBuilder.RenameIndex(name: "IX_AssessmentOptions_QuestionId", table: "AssessmentOptions", newName: "IX_AssessmentOptions_PartId");
            migrationBuilder.Sql(@"
UPDATE o SET o.[PartId] = p.[Id]
FROM [AssessmentOptions] o JOIN [AssessmentQuestionParts] p ON p.[QuestionId] = o.[PartId];");

            // 3b. exams: one section «القسم 1» with the picks/rules of the v1 Source, and two bands from the pass mark.
            migrationBuilder.Sql(@"
INSERT INTO [AssessmentSections] ([AssessmentId], [Order], [Name], [NameEn], [CreatedAt])
SELECT a.[Id], 0, N'القسم 1', N'Section 1', SYSUTCDATETIME() FROM [Assessments] a;

DELETE r FROM [AssessmentCategoryRules] r JOIN [Assessments] a ON a.[Id] = r.[AssessmentId] WHERE a.[Source] = N'Fixed';
DELETE f FROM [AssessmentFixedQuestions] f JOIN [Assessments] a ON a.[Id] = f.[AssessmentId] WHERE a.[Source] = N'RandomByCategory';

UPDATE f SET f.[SectionId] = s.[Id]
FROM [AssessmentFixedQuestions] f JOIN [AssessmentSections] s ON s.[AssessmentId] = f.[AssessmentId];
UPDATE r SET r.[SectionId] = s.[Id], r.[QuestionPoints] = 1
FROM [AssessmentCategoryRules] r JOIN [AssessmentSections] s ON s.[AssessmentId] = r.[AssessmentId];

INSERT INTO [AssessmentResultBands] ([AssessmentId], [MinPercent], [MaxPercent], [Label], [LabelEn], [Tone], [RequiresRetake], [CreatedAt])
SELECT a.[Id], a.[PassingPercent], 100, N'ناجح', N'Passed', N'Success', 0, SYSUTCDATETIME() FROM [Assessments] a;
INSERT INTO [AssessmentResultBands] ([AssessmentId], [MinPercent], [MaxPercent], [Label], [LabelEn], [Tone], [RequiresRetake], [CreatedAt])
SELECT a.[Id], 0, a.[PassingPercent] - 1, N'لم يجتز', N'Not passed', N'Danger', 0, SYSUTCDATETIME() FROM [Assessments] a WHERE a.[PassingPercent] > 0;");

            // 3c. attempts: one snapshot section, one snapshot part per question (1 point), options re-pointed, status + points + band.
            migrationBuilder.Sql(@"
INSERT INTO [AssessmentAttemptSections] ([AttemptId], [Order], [NameSnapshot], [NameEnSnapshot], [MaxPoints], [Score], [RedLineFailed], [CreatedAt])
SELECT t.[Id], 0, N'القسم 1', N'Section 1', t.[TotalCount], CASE WHEN t.[SubmittedAt] IS NULL THEN NULL ELSE t.[CorrectCount] END, 0, SYSUTCDATETIME()
FROM [AssessmentAttempts] t;

UPDATE q SET q.[AttemptSectionId] = s.[Id], q.[Points] = 1,
    q.[AwardedPoints] = CASE q.[IsAnsweredCorrectly] WHEN 1 THEN 1 WHEN 0 THEN 0 ELSE NULL END
FROM [AssessmentAttemptQuestions] q JOIN [AssessmentAttemptSections] s ON s.[AttemptId] = q.[AttemptId];

INSERT INTO [AssessmentAttemptParts] ([AttemptQuestionId], [Order], [Type], [Points], [IsRedLine], [NumericTolerance], [MaxChars], [AwardedPoints], [AutoGraded], [RedLineFailed], [CreatedAt])
SELECT q.[Id], 0, q.[Type], 1, 0, 0, 3000, q.[AwardedPoints], CASE WHEN t.[SubmittedAt] IS NULL THEN 0 ELSE 1 END, 0, SYSUTCDATETIME()
FROM [AssessmentAttemptQuestions] q JOIN [AssessmentAttempts] t ON t.[Id] = q.[AttemptId];");

            migrationBuilder.DropForeignKey(
                name: "FK_AssessmentAttemptOptions_AssessmentAttemptQuestions_AttemptQuestionId",
                table: "AssessmentAttemptOptions");
            migrationBuilder.RenameColumn(name: "AttemptQuestionId", table: "AssessmentAttemptOptions", newName: "AttemptPartId");
            migrationBuilder.RenameIndex(name: "IX_AssessmentAttemptOptions_AttemptQuestionId", table: "AssessmentAttemptOptions", newName: "IX_AssessmentAttemptOptions_AttemptPartId");
            migrationBuilder.Sql(@"
UPDATE o SET o.[AttemptPartId] = p.[Id]
FROM [AssessmentAttemptOptions] o JOIN [AssessmentAttemptParts] p ON p.[AttemptQuestionId] = o.[AttemptPartId];

UPDATE [AssessmentAttempts] SET
    [Status] = CASE WHEN [SubmittedAt] IS NULL THEN N'InProgress' WHEN [ResultReleasedAt] IS NOT NULL THEN N'Released' ELSE N'Graded' END,
    [MaxPoints] = [TotalCount],
    [TotalPoints] = CASE WHEN [SubmittedAt] IS NULL THEN 0 ELSE [CorrectCount] END,
    [GradedAt] = [SubmittedAt],
    [BandLabel] = CASE WHEN [SubmittedAt] IS NULL THEN NULL WHEN [Passed] = 1 THEN N'ناجح' ELSE N'لم يجتز' END,
    [BandLabelEn] = CASE WHEN [SubmittedAt] IS NULL THEN NULL WHEN [Passed] = 1 THEN N'Passed' ELSE N'Not passed' END,
    [BandTone] = CASE WHEN [SubmittedAt] IS NOT NULL AND [Passed] = 0 THEN N'Danger' ELSE N'Success' END;");

            // ------------------------------------------------------------ 4. drop what v2 no longer has
            migrationBuilder.DropColumn(name: "Source", table: "Assessments");
            migrationBuilder.DropColumn(name: "Type", table: "AssessmentQuestions");
            migrationBuilder.DropColumn(name: "Type", table: "AssessmentAttemptQuestions");
            migrationBuilder.DropColumn(name: "IsAnsweredCorrectly", table: "AssessmentAttemptQuestions");

            // exam FKs on picks/rules become Restrict (the cascade now comes through the section)
            migrationBuilder.DropForeignKey(name: "FK_AssessmentCategoryRules_Assessments_AssessmentId", table: "AssessmentCategoryRules");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentFixedQuestions_Assessments_AssessmentId", table: "AssessmentFixedQuestions");
            migrationBuilder.DropIndex(name: "IX_AssessmentCategoryRules_AssessmentId_CategoryId", table: "AssessmentCategoryRules");

            // ------------------------------------------------------------ 5. indexes + foreign keys
            migrationBuilder.CreateIndex(name: "IX_AssessmentQuestionParts_QuestionId_Order", table: "AssessmentQuestionParts", columns: new[] { "QuestionId", "Order" });
            migrationBuilder.CreateIndex(name: "IX_AssessmentRubricItems_PartId", table: "AssessmentRubricItems", column: "PartId");
            migrationBuilder.CreateIndex(name: "IX_AssessmentSections_AssessmentId_Order", table: "AssessmentSections", columns: new[] { "AssessmentId", "Order" });
            migrationBuilder.CreateIndex(name: "IX_AssessmentResultBands_AssessmentId", table: "AssessmentResultBands", column: "AssessmentId");
            migrationBuilder.CreateIndex(name: "IX_AssessmentAttemptSections_AttemptId_Order", table: "AssessmentAttemptSections", columns: new[] { "AttemptId", "Order" });
            migrationBuilder.CreateIndex(name: "IX_AssessmentAttemptParts_AttemptQuestionId_Order", table: "AssessmentAttemptParts", columns: new[] { "AttemptQuestionId", "Order" });
            migrationBuilder.CreateIndex(name: "IX_AssessmentAttemptRubricItems_AttemptPartId", table: "AssessmentAttemptRubricItems", column: "AttemptPartId");
            migrationBuilder.CreateIndex(name: "IX_AssessmentFixedQuestions_SectionId", table: "AssessmentFixedQuestions", column: "SectionId");
            migrationBuilder.CreateIndex(name: "IX_AssessmentCategoryRules_AssessmentId", table: "AssessmentCategoryRules", column: "AssessmentId");
            migrationBuilder.CreateIndex(
                name: "IX_AssessmentCategoryRules_SectionId_CategoryId_QuestionPoints",
                table: "AssessmentCategoryRules",
                columns: new[] { "SectionId", "CategoryId", "QuestionPoints" },
                unique: true);
            migrationBuilder.CreateIndex(name: "IX_AssessmentAttempts_Status", table: "AssessmentAttempts", column: "Status");
            migrationBuilder.CreateIndex(name: "IX_AssessmentAttempts_TrainingTaskId", table: "AssessmentAttempts", column: "TrainingTaskId");
            migrationBuilder.CreateIndex(name: "IX_AssessmentAttemptQuestions_AttemptSectionId", table: "AssessmentAttemptQuestions", column: "AttemptSectionId");

            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentOptions_AssessmentQuestionParts_PartId",
                table: "AssessmentOptions", column: "PartId",
                principalTable: "AssessmentQuestionParts", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentAttemptOptions_AssessmentAttemptParts_AttemptPartId",
                table: "AssessmentAttemptOptions", column: "AttemptPartId",
                principalTable: "AssessmentAttemptParts", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentAttemptQuestions_AssessmentAttemptSections_AttemptSectionId",
                table: "AssessmentAttemptQuestions", column: "AttemptSectionId",
                principalTable: "AssessmentAttemptSections", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentAttempts_WorkTasks_TrainingTaskId",
                table: "AssessmentAttempts", column: "TrainingTaskId",
                principalTable: "WorkTasks", principalColumn: "Id", onDelete: ReferentialAction.SetNull);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentCategoryRules_AssessmentSections_SectionId",
                table: "AssessmentCategoryRules", column: "SectionId",
                principalTable: "AssessmentSections", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentCategoryRules_Assessments_AssessmentId",
                table: "AssessmentCategoryRules", column: "AssessmentId",
                principalTable: "Assessments", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentFixedQuestions_AssessmentSections_SectionId",
                table: "AssessmentFixedQuestions", column: "SectionId",
                principalTable: "AssessmentSections", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentFixedQuestions_Assessments_AssessmentId",
                table: "AssessmentFixedQuestions", column: "AssessmentId",
                principalTable: "Assessments", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_AssessmentAttemptOptions_AssessmentAttemptParts_AttemptPartId", table: "AssessmentAttemptOptions");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentAttemptQuestions_AssessmentAttemptSections_AttemptSectionId", table: "AssessmentAttemptQuestions");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentAttempts_WorkTasks_TrainingTaskId", table: "AssessmentAttempts");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentCategoryRules_AssessmentSections_SectionId", table: "AssessmentCategoryRules");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentCategoryRules_Assessments_AssessmentId", table: "AssessmentCategoryRules");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentFixedQuestions_AssessmentSections_SectionId", table: "AssessmentFixedQuestions");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentFixedQuestions_Assessments_AssessmentId", table: "AssessmentFixedQuestions");
            migrationBuilder.DropForeignKey(name: "FK_AssessmentOptions_AssessmentQuestionParts_PartId", table: "AssessmentOptions");

            // v1 columns back, filled from the first part of each question (other parts are lost).
            migrationBuilder.AddColumn<string>(name: "Source", table: "Assessments", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Fixed");
            migrationBuilder.AddColumn<string>(name: "Type", table: "AssessmentQuestions", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "SingleChoice");
            migrationBuilder.AddColumn<bool>(name: "IsAnsweredCorrectly", table: "AssessmentAttemptQuestions", type: "bit", nullable: true);
            migrationBuilder.AddColumn<string>(name: "Type", table: "AssessmentAttemptQuestions", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "SingleChoice");
            migrationBuilder.Sql(@"
UPDATE q SET q.[Type] = CASE WHEN p.[Type] IN (N'SingleChoice', N'TrueFalse', N'MultipleChoice') THEN p.[Type] ELSE N'SingleChoice' END
FROM [AssessmentQuestions] q JOIN [AssessmentQuestionParts] p ON p.[QuestionId] = q.[Id] AND p.[Order] = 0;
UPDATE o SET o.[PartId] = p.[QuestionId] FROM [AssessmentOptions] o JOIN [AssessmentQuestionParts] p ON p.[Id] = o.[PartId];
UPDATE q SET q.[Type] = CASE WHEN p.[Type] IN (N'SingleChoice', N'TrueFalse', N'MultipleChoice') THEN p.[Type] ELSE N'SingleChoice' END,
    q.[IsAnsweredCorrectly] = CASE WHEN q.[AwardedPoints] IS NULL THEN NULL WHEN q.[AwardedPoints] >= q.[Points] THEN 1 ELSE 0 END
FROM [AssessmentAttemptQuestions] q JOIN [AssessmentAttemptParts] p ON p.[AttemptQuestionId] = q.[Id] AND p.[Order] = 0;
UPDATE o SET o.[AttemptPartId] = p.[AttemptQuestionId] FROM [AssessmentAttemptOptions] o JOIN [AssessmentAttemptParts] p ON p.[Id] = o.[AttemptPartId];
UPDATE a SET a.[Source] = N'RandomByCategory' FROM [Assessments] a WHERE EXISTS (SELECT 1 FROM [AssessmentCategoryRules] r WHERE r.[AssessmentId] = a.[Id]);");

            migrationBuilder.DropTable(name: "AssessmentAttemptRubricItems");
            migrationBuilder.DropTable(name: "AssessmentRubricItems");
            migrationBuilder.DropTable(name: "AssessmentResultBands");
            migrationBuilder.DropTable(name: "AssessmentAttemptParts");
            migrationBuilder.DropTable(name: "AssessmentQuestionParts");

            migrationBuilder.DropIndex(name: "IX_AssessmentFixedQuestions_SectionId", table: "AssessmentFixedQuestions");
            migrationBuilder.DropIndex(name: "IX_AssessmentCategoryRules_AssessmentId", table: "AssessmentCategoryRules");
            migrationBuilder.DropIndex(name: "IX_AssessmentCategoryRules_SectionId_CategoryId_QuestionPoints", table: "AssessmentCategoryRules");
            migrationBuilder.DropIndex(name: "IX_AssessmentAttempts_Status", table: "AssessmentAttempts");
            migrationBuilder.DropIndex(name: "IX_AssessmentAttempts_TrainingTaskId", table: "AssessmentAttempts");
            migrationBuilder.DropIndex(name: "IX_AssessmentAttemptQuestions_AttemptSectionId", table: "AssessmentAttemptQuestions");

            migrationBuilder.DropTable(name: "AssessmentAttemptSections");
            migrationBuilder.DropTable(name: "AssessmentSections");

            migrationBuilder.DropColumn(name: "Points", table: "AssessmentQuestions");
            migrationBuilder.DropColumn(name: "SkillType", table: "AssessmentQuestions");
            migrationBuilder.DropColumn(name: "SectionId", table: "AssessmentFixedQuestions");
            migrationBuilder.DropColumn(name: "QuestionPoints", table: "AssessmentCategoryRules");
            migrationBuilder.DropColumn(name: "SectionId", table: "AssessmentCategoryRules");
            migrationBuilder.DropColumn(name: "BandLabel", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "BandLabelEn", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "BandRequiresRetake", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "BandTone", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "GradedAt", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "GradedByUserId", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "GraderComment", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "MaxPoints", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "RedLineFailed", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "Status", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "TotalPoints", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "TrainingTaskId", table: "AssessmentAttempts");
            migrationBuilder.DropColumn(name: "AttemptSectionId", table: "AssessmentAttemptQuestions");
            migrationBuilder.DropColumn(name: "AwardedPoints", table: "AssessmentAttemptQuestions");
            migrationBuilder.DropColumn(name: "Points", table: "AssessmentAttemptQuestions");
            migrationBuilder.DropColumn(name: "SkillType", table: "AssessmentAttemptQuestions");

            migrationBuilder.AlterColumn<string>(
                name: "Stem", table: "AssessmentQuestions", type: "nvarchar(1000)", maxLength: 1000, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(4000)", oldMaxLength: 4000);
            migrationBuilder.AlterColumn<string>(
                name: "StemEn", table: "AssessmentQuestions", type: "nvarchar(1000)", maxLength: 1000, nullable: true,
                oldClrType: typeof(string), oldType: "nvarchar(4000)", oldMaxLength: 4000, oldNullable: true);
            migrationBuilder.RenameColumn(name: "Stem", table: "AssessmentQuestions", newName: "Text");
            migrationBuilder.RenameColumn(name: "StemEn", table: "AssessmentQuestions", newName: "TextEn");
            migrationBuilder.AlterColumn<string>(
                name: "StemSnapshot", table: "AssessmentAttemptQuestions", type: "nvarchar(1000)", maxLength: 1000, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(4000)", oldMaxLength: 4000);
            migrationBuilder.AlterColumn<string>(
                name: "StemEnSnapshot", table: "AssessmentAttemptQuestions", type: "nvarchar(1000)", maxLength: 1000, nullable: true,
                oldClrType: typeof(string), oldType: "nvarchar(4000)", oldMaxLength: 4000, oldNullable: true);
            migrationBuilder.RenameColumn(name: "StemSnapshot", table: "AssessmentAttemptQuestions", newName: "TextSnapshot");
            migrationBuilder.RenameColumn(name: "StemEnSnapshot", table: "AssessmentAttemptQuestions", newName: "TextEnSnapshot");

            migrationBuilder.RenameColumn(name: "PartId", table: "AssessmentOptions", newName: "QuestionId");
            migrationBuilder.RenameIndex(name: "IX_AssessmentOptions_PartId", table: "AssessmentOptions", newName: "IX_AssessmentOptions_QuestionId");
            migrationBuilder.RenameColumn(name: "AttemptPartId", table: "AssessmentAttemptOptions", newName: "AttemptQuestionId");
            migrationBuilder.RenameIndex(name: "IX_AssessmentAttemptOptions_AttemptPartId", table: "AssessmentAttemptOptions", newName: "IX_AssessmentAttemptOptions_AttemptQuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_AssessmentCategoryRules_AssessmentId_CategoryId",
                table: "AssessmentCategoryRules",
                columns: new[] { "AssessmentId", "CategoryId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentAttemptOptions_AssessmentAttemptQuestions_AttemptQuestionId",
                table: "AssessmentAttemptOptions", column: "AttemptQuestionId",
                principalTable: "AssessmentAttemptQuestions", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentCategoryRules_Assessments_AssessmentId",
                table: "AssessmentCategoryRules", column: "AssessmentId",
                principalTable: "Assessments", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentFixedQuestions_Assessments_AssessmentId",
                table: "AssessmentFixedQuestions", column: "AssessmentId",
                principalTable: "Assessments", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_AssessmentOptions_AssessmentQuestions_QuestionId",
                table: "AssessmentOptions", column: "QuestionId",
                principalTable: "AssessmentQuestions", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
        }
    }
}
