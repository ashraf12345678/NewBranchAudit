using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDepartmentSystemFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsBackfilled",
                table: "WorkOrders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsOperations",
                table: "Departments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsQuality",
                table: "Departments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Departments_OneMaintenance",
                table: "Departments",
                column: "IsMaintenance",
                unique: true,
                filter: "[IsMaintenance] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Departments_OneOperations",
                table: "Departments",
                column: "IsOperations",
                unique: true,
                filter: "[IsOperations] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Departments_OneQuality",
                table: "Departments",
                column: "IsQuality",
                unique: true,
                filter: "[IsQuality] = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Departments_OneSystemRole",
                table: "Departments",
                sql: "CAST([IsMaintenance] AS int) + CAST([IsOperations] AS int) + CAST([IsQuality] AS int) <= 1");

            // Data step (hand-added, 2026-10-07): ONE-TIME convenience only — the app never looks a
            // department up by name. For each flag: if no department carries it yet and exactly one
            // ACTIVE department has the canonical name, flag that one. Every outcome is PRINTed (shown
            // when the exported sql/AddDepartmentSystemFlags.sql is run by hand); anything left unflagged
            // is shown as a warning on the Departments page. EXEC so the idempotent script compiles
            // before the new columns exist.
            migrationBuilder.Sql(@"EXEC(N'
DECLARE @n int, @name nvarchar(200);

-- Maintenance: AddMaintenanceFoundation already tried «الصيانة» once; report what it left, retry only if nothing is flagged.
SELECT @n = COUNT(*) FROM [Departments] WHERE [IsMaintenance] = 1;
IF @n > 0
BEGIN
    SELECT TOP 1 @name = [Name] FROM [Departments] WHERE [IsMaintenance] = 1;
    PRINT N''IsMaintenance: already set on «'' + @name + N''» (by the AddMaintenanceFoundation name step). Nothing changed.'';
END
ELSE IF (SELECT COUNT(*) FROM [Departments] WHERE [Name] = N''الصيانة'' AND [IsActive] = 1) = 1
BEGIN
    UPDATE [Departments] SET [IsMaintenance] = 1 WHERE [Name] = N''الصيانة'' AND [IsActive] = 1;
    PRINT N''IsMaintenance: was set on NO department; now set on «الصيانة» by name match ('' + CAST(@@ROWCOUNT AS nvarchar(10)) + N'' row).'';
END
ELSE
    PRINT N''IsMaintenance: NOT SET — no active department named exactly «الصيانة». Mark it on the Departments page («دور القسم في النظام» → قسم صيانة).'';

-- Operations: «التشغيل»
IF EXISTS (SELECT 1 FROM [Departments] WHERE [IsOperations] = 1)
    PRINT N''IsOperations: already set. Nothing changed.'';
ELSE IF (SELECT COUNT(*) FROM [Departments] WHERE [Name] = N''التشغيل'' AND [IsActive] = 1 AND [IsMaintenance] = 0) = 1
BEGIN
    UPDATE [Departments] SET [IsOperations] = 1 WHERE [Name] = N''التشغيل'' AND [IsActive] = 1 AND [IsMaintenance] = 0;
    PRINT N''IsOperations: set on «التشغيل» by name match ('' + CAST(@@ROWCOUNT AS nvarchar(10)) + N'' row).'';
END
ELSE
    PRINT N''IsOperations: NOT SET — no active department named exactly «التشغيل». Mark it on the Departments page (قسم تشغيل).'';

-- Quality: «الجودة»
IF EXISTS (SELECT 1 FROM [Departments] WHERE [IsQuality] = 1)
    PRINT N''IsQuality: already set. Nothing changed.'';
ELSE IF (SELECT COUNT(*) FROM [Departments] WHERE [Name] = N''الجودة'' AND [IsActive] = 1 AND [IsMaintenance] = 0 AND [IsOperations] = 0) = 1
BEGIN
    UPDATE [Departments] SET [IsQuality] = 1 WHERE [Name] = N''الجودة'' AND [IsActive] = 1 AND [IsMaintenance] = 0 AND [IsOperations] = 0;
    PRINT N''IsQuality: set on «الجودة» by name match ('' + CAST(@@ROWCOUNT AS nvarchar(10)) + N'' row).'';
END
ELSE
    PRINT N''IsQuality: NOT SET — no active department named exactly «الجودة». Mark it on the Departments page (قسم جودة).'';
');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Departments_OneMaintenance",
                table: "Departments");

            migrationBuilder.DropIndex(
                name: "IX_Departments_OneOperations",
                table: "Departments");

            migrationBuilder.DropIndex(
                name: "IX_Departments_OneQuality",
                table: "Departments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Departments_OneSystemRole",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "IsBackfilled",
                table: "WorkOrders");

            migrationBuilder.DropColumn(
                name: "IsOperations",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "IsQuality",
                table: "Departments");
        }
    }
}
