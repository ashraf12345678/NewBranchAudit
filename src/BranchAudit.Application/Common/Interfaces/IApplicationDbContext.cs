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

    // 2026-10-21: Sales («المبيعات»), phase 1
    DbSet<DailySalesEntry> DailySalesEntries { get; }
    DbSet<SalesShiftEntry> SalesShiftEntries { get; }
    DbSet<DailySalesChannelLine> DailySalesChannelLines { get; }
    DbSet<DailySalesAppLine> DailySalesAppLines { get; }
    DbSet<DailySalesPaymentLine> DailySalesPaymentLines { get; }
    DbSet<SalesAttachment> SalesAttachments { get; }
    DbSet<SalesApp> SalesApps { get; }
    DbSet<SalesAppCommissionRate> SalesAppCommissionRates { get; }
    DbSet<SalesPaymentMethodSetting> SalesPaymentMethodSettings { get; }

    // 2026-11-22: Inventory («المخزن»), phase 1
    DbSet<ItemSection> ItemSections { get; }
    DbSet<InventoryItem> InventoryItems { get; }
    DbSet<StockLocation> StockLocations { get; }
    DbSet<StockBalance> StockBalances { get; }
    DbSet<StockMovement> StockMovements { get; }
    DbSet<StockRequest> StockRequests { get; }
    DbSet<StockRequestLine> StockRequestLines { get; }
    DbSet<StockRequestAttachment> StockRequestAttachments { get; }
    // 2026-11-28: Inventory phase 2 — branch daily inventory, branch minimums, transfers between branches.
    DbSet<BranchInventoryDay> BranchInventoryDays { get; }
    DbSet<BranchInventoryDayReopen> BranchInventoryDayReopens { get; }
    DbSet<BranchInventoryEntry> BranchInventoryEntries { get; }
    DbSet<BranchItemMinimum> BranchItemMinimums { get; }
    DbSet<StockTransfer> StockTransfers { get; }
    DbSet<StockTransferLine> StockTransferLines { get; }
    DbSet<StockTransferAttachment> StockTransferAttachments { get; }
    // 2026-11-28: menu & recipes (inventory phase 3)
    DbSet<ProductCategory> ProductCategories { get; }
    DbSet<Product> Products { get; }
    DbSet<ProductSize> ProductSizes { get; }
    DbSet<RecipeLine> RecipeLines { get; }
    DbSet<ProductSizeRecipeOverride> ProductSizeRecipeOverrides { get; }
    DbSet<RecipeVersion> RecipeVersions { get; }
    DbSet<MenuBranchProduct> MenuBranchProducts { get; }
    DbSet<MenuBranchProductSize> MenuBranchProductSizes { get; }
    DbSet<ItemCostHistory> ItemCostHistories { get; }

    // 2026-12-01: POS «نقطة البيع» (inventory phase 4) — queried ONLY by the POS module (WebApi/Services/Pos, Controllers/Pos*).
    DbSet<BranchAudit.Domain.Pos.PosOrder> PosOrders { get; }
    DbSet<BranchAudit.Domain.Pos.PosOrderLine> PosOrderLines { get; }
    DbSet<BranchAudit.Domain.Pos.PosPayment> PosPayments { get; }
    DbSet<BranchAudit.Domain.Pos.PosSequence> PosSequences { get; }
    DbSet<BranchAudit.Domain.Pos.PosSettings> PosSettings { get; }
    DbSet<BranchAudit.Domain.Pos.PosBranchSetting> PosBranchSettings { get; }
    DbSet<BranchAudit.Domain.Pos.PosShiftClose> PosShiftCloses { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة» (ResubmitAuditCommand): one explicit transaction
    /// around "re-check the tickets → delete the old ones → save the new result", which needs two
    /// SaveChangesAsync calls (the filtered unique index on Ticket.SourceAuditAnswerId).</summary>
    Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        System.Data.IsolationLevel isolationLevel, CancellationToken cancellationToken = default);
}
