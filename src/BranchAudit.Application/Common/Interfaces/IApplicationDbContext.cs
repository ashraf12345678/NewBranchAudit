using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Common.Interfaces;

/// <summary>
/// Abstraction over the EF Core DbContext so the Application layer depends
/// only on this interface, not on Infrastructure. Implemented by
/// ApplicationDbContext in the Infrastructure project.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<Branch> Branches { get; }
    DbSet<SupervisorBranch> SupervisorBranches { get; }

    DbSet<AuditTemplate> AuditTemplates { get; }
    DbSet<AuditCategory> AuditCategories { get; }
    DbSet<AuditQuestion> AuditQuestions { get; }

    DbSet<Audit> Audits { get; }
    DbSet<AuditAnswer> AuditAnswers { get; }
    DbSet<AuditAnswerAttachment> AuditAnswerAttachments { get; }
    DbSet<AuditCategoryScore> AuditCategoryScores { get; }

    DbSet<TicketType> TicketTypes { get; }
    DbSet<Ticket> Tickets { get; }
    DbSet<TicketStatusLog> TicketStatusLogs { get; }
    DbSet<TicketAttachment> TicketAttachments { get; }
    DbSet<Department> Departments { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<Visit> Visits { get; }
    /// <summary>2026-10-09: «زيارة مجمّعة».</summary>
    DbSet<VisitGroup> VisitGroups { get; }

    /// <summary>2026-10-09: positions («المسمى الوظيفي») + their permission grants.</summary>
    DbSet<Position> Positions { get; }
    DbSet<PositionPermission> PositionPermissions { get; }
    /// <summary>2026-10-10 (phase 4): «فروعه» branches + escalation steps sent.</summary>
    DbSet<UserBranch> UserBranches { get; }
    DbSet<Escalation> Escalations { get; }
    DbSet<CompanySettings> CompanySettings { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<WorkTask> WorkTasks { get; }
    DbSet<TaskComment> TaskComments { get; }

    // 2026-10-12: Trello board («المهام»)
    DbSet<TaskLabel> TaskLabels { get; }
    DbSet<WorkTaskLabel> WorkTaskLabels { get; }
    DbSet<TaskChecklistItem> TaskChecklistItems { get; }
    DbSet<TaskColumn> TaskColumns { get; }
    DbSet<TaskAttachment> TaskAttachments { get; }

    // 2026-10-02: Employee Assessments (التقييمات)
    DbSet<AssessmentCategory> AssessmentCategories { get; }
    DbSet<AssessmentQuestion> AssessmentQuestions { get; }
    DbSet<AssessmentOption> AssessmentOptions { get; }
    DbSet<Assessment> Assessments { get; }
    DbSet<AssessmentFixedQuestion> AssessmentFixedQuestions { get; }
    DbSet<AssessmentCategoryRule> AssessmentCategoryRules { get; }
    DbSet<AssessmentAssignment> AssessmentAssignments { get; }
    DbSet<AssessmentAttempt> AssessmentAttempts { get; }
    DbSet<AssessmentAttemptQuestion> AssessmentAttemptQuestions { get; }
    DbSet<AssessmentAttemptOption> AssessmentAttemptOptions { get; }
    // 2026-10-02 (v2): parts, rubric, sections, bands + their attempt snapshots
    DbSet<AssessmentQuestionPart> AssessmentQuestionParts { get; }
    DbSet<AssessmentRubricItem> AssessmentRubricItems { get; }
    DbSet<AssessmentSection> AssessmentSections { get; }
    DbSet<AssessmentResultBand> AssessmentResultBands { get; }
    DbSet<AssessmentAttemptSection> AssessmentAttemptSections { get; }
    DbSet<AssessmentAttemptPart> AssessmentAttemptParts { get; }
    DbSet<AssessmentAttemptRubricItem> AssessmentAttemptRubricItems { get; }

    // 2026-10-06: Maintenance module (الصيانة), phase 1
    DbSet<MaintenanceCategory> MaintenanceCategories { get; }
    DbSet<Supplier> Suppliers { get; }
    DbSet<Asset> Assets { get; }
    DbSet<MaintenanceSettings> MaintenanceSettings { get; }
    DbSet<WorkOrder> WorkOrders { get; }
    DbSet<WorkOrderStageLog> WorkOrderStageLogs { get; }
    DbSet<Quotation> Quotations { get; }
    DbSet<MaintenanceApprovalLog> MaintenanceApprovalLogs { get; }
    // 2026-10-06: maintenance phase 4
    DbSet<MaintenanceBudget> MaintenanceBudgets { get; }
    DbSet<MaintenanceSettingsChangeLog> MaintenanceSettingsChangeLogs { get; }

    // 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1
    DbSet<CoffeeBean> CoffeeBeans { get; }
    DbSet<CoffeeRecipe> CoffeeRecipes { get; }
    DbSet<CalibrationSession> CalibrationSessions { get; }
    DbSet<CalibrationEntry> CalibrationEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة» (ResubmitAuditCommand): one explicit transaction
    /// around "re-check the tickets → delete the old ones → save the new result", which needs two
    /// SaveChangesAsync calls (the filtered unique index on Ticket.SourceAuditAnswerId).</summary>
    Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        System.Data.IsolationLevel isolationLevel, CancellationToken cancellationToken = default);
}
