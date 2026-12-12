using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Infrastructure.Persistence;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>, IApplicationDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<SupervisorBranch> SupervisorBranches => Set<SupervisorBranch>();

    public DbSet<AuditTemplate> AuditTemplates => Set<AuditTemplate>();
    public DbSet<AuditCategory> AuditCategories => Set<AuditCategory>();
    public DbSet<AuditQuestion> AuditQuestions => Set<AuditQuestion>();

    public DbSet<Audit> Audits => Set<Audit>();
    public DbSet<AuditAnswer> AuditAnswers => Set<AuditAnswer>();
    public DbSet<AuditAnswerAttachment> AuditAnswerAttachments => Set<AuditAnswerAttachment>();
    public DbSet<AuditCategoryScore> AuditCategoryScores => Set<AuditCategoryScore>();

    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketStatusLog> TicketStatusLogs => Set<TicketStatusLog>();
    public DbSet<TicketAttachment> TicketAttachments => Set<TicketAttachment>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<VisitGroup> VisitGroups => Set<VisitGroup>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<PositionPermission> PositionPermissions => Set<PositionPermission>();
    public DbSet<UserBranch> UserBranches => Set<UserBranch>();
    public DbSet<Escalation> Escalations => Set<Escalation>();
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<WorkTask> WorkTasks => Set<WorkTask>();
    public DbSet<TaskComment> TaskComments => Set<TaskComment>();
    public DbSet<TaskLabel> TaskLabels => Set<TaskLabel>();
    public DbSet<WorkTaskLabel> WorkTaskLabels => Set<WorkTaskLabel>();
    public DbSet<TaskChecklistItem> TaskChecklistItems => Set<TaskChecklistItem>();
    public DbSet<TaskColumn> TaskColumns => Set<TaskColumn>();
    public DbSet<TaskAttachment> TaskAttachments => Set<TaskAttachment>();

    // 2026-10-02: Employee Assessments (التقييمات)
    public DbSet<AssessmentCategory> AssessmentCategories => Set<AssessmentCategory>();
    public DbSet<AssessmentQuestion> AssessmentQuestions => Set<AssessmentQuestion>();
    public DbSet<AssessmentOption> AssessmentOptions => Set<AssessmentOption>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<AssessmentFixedQuestion> AssessmentFixedQuestions => Set<AssessmentFixedQuestion>();
    public DbSet<AssessmentCategoryRule> AssessmentCategoryRules => Set<AssessmentCategoryRule>();
    public DbSet<AssessmentAssignment> AssessmentAssignments => Set<AssessmentAssignment>();
    public DbSet<AssessmentAttempt> AssessmentAttempts => Set<AssessmentAttempt>();
    public DbSet<AssessmentAttemptQuestion> AssessmentAttemptQuestions => Set<AssessmentAttemptQuestion>();
    public DbSet<AssessmentAttemptOption> AssessmentAttemptOptions => Set<AssessmentAttemptOption>();
    // 2026-10-02 (v2): parts, rubric, sections, bands + their attempt snapshots
    public DbSet<AssessmentQuestionPart> AssessmentQuestionParts => Set<AssessmentQuestionPart>();
    public DbSet<AssessmentRubricItem> AssessmentRubricItems => Set<AssessmentRubricItem>();
    public DbSet<AssessmentSection> AssessmentSections => Set<AssessmentSection>();
    public DbSet<AssessmentResultBand> AssessmentResultBands => Set<AssessmentResultBand>();
    public DbSet<AssessmentAttemptSection> AssessmentAttemptSections => Set<AssessmentAttemptSection>();
    public DbSet<AssessmentAttemptPart> AssessmentAttemptParts => Set<AssessmentAttemptPart>();
    public DbSet<AssessmentAttemptRubricItem> AssessmentAttemptRubricItems => Set<AssessmentAttemptRubricItem>();

    // 2026-10-06: Maintenance module (الصيانة), phase 1
    public DbSet<MaintenanceCategory> MaintenanceCategories => Set<MaintenanceCategory>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<MaintenanceSettings> MaintenanceSettings => Set<MaintenanceSettings>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<WorkOrderStageLog> WorkOrderStageLogs => Set<WorkOrderStageLog>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<MaintenanceApprovalLog> MaintenanceApprovalLogs => Set<MaintenanceApprovalLog>();
    // 2026-10-06: maintenance phase 4
    public DbSet<MaintenanceBudget> MaintenanceBudgets => Set<MaintenanceBudget>();
    public DbSet<MaintenanceSettingsChangeLog> MaintenanceSettingsChangeLogs => Set<MaintenanceSettingsChangeLog>();

    // 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1
    public DbSet<CoffeeBean> CoffeeBeans => Set<CoffeeBean>();
    public DbSet<CoffeeRecipe> CoffeeRecipes => Set<CoffeeRecipe>();
    public DbSet<CalibrationSession> CalibrationSessions => Set<CalibrationSession>();
    public DbSet<CalibrationEntry> CalibrationEntries => Set<CalibrationEntry>();

    // 2026-10-21: Sales («المبيعات»), phase 1
    public DbSet<DailySalesEntry> DailySalesEntries => Set<DailySalesEntry>();
    public DbSet<SalesShiftEntry> SalesShiftEntries => Set<SalesShiftEntry>();
    public DbSet<DailySalesChannelLine> DailySalesChannelLines => Set<DailySalesChannelLine>();
    public DbSet<DailySalesAppLine> DailySalesAppLines => Set<DailySalesAppLine>();
    public DbSet<DailySalesPaymentLine> DailySalesPaymentLines => Set<DailySalesPaymentLine>();
    public DbSet<SalesAttachment> SalesAttachments => Set<SalesAttachment>();
    public DbSet<SalesApp> SalesApps => Set<SalesApp>();
    public DbSet<SalesAppCommissionRate> SalesAppCommissionRates => Set<SalesAppCommissionRate>();
    public DbSet<SalesPaymentMethodSetting> SalesPaymentMethodSettings => Set<SalesPaymentMethodSetting>();

    // 2026-11-22: Inventory («المخزن»), phase 1
    public DbSet<ItemSection> ItemSections => Set<ItemSection>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<StockLocation> StockLocations => Set<StockLocation>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockRequest> StockRequests => Set<StockRequest>();
    public DbSet<StockRequestLine> StockRequestLines => Set<StockRequestLine>();
    public DbSet<StockRequestAttachment> StockRequestAttachments => Set<StockRequestAttachment>();
    // 2026-11-28: Inventory phase 2.
    public DbSet<BranchInventoryDay> BranchInventoryDays => Set<BranchInventoryDay>();
    public DbSet<BranchInventoryDayReopen> BranchInventoryDayReopens => Set<BranchInventoryDayReopen>();
    public DbSet<BranchInventoryEntry> BranchInventoryEntries => Set<BranchInventoryEntry>();
    public DbSet<BranchItemMinimum> BranchItemMinimums => Set<BranchItemMinimum>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    public DbSet<StockTransferAttachment> StockTransferAttachments => Set<StockTransferAttachment>();
    // 2026-11-28: menu & recipes (inventory phase 3)
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductSize> ProductSizes => Set<ProductSize>();
    public DbSet<RecipeLine> RecipeLines => Set<RecipeLine>();
    public DbSet<ProductSizeRecipeOverride> ProductSizeRecipeOverrides => Set<ProductSizeRecipeOverride>();
    public DbSet<RecipeVersion> RecipeVersions => Set<RecipeVersion>();
    public DbSet<MenuBranchProduct> MenuBranchProducts => Set<MenuBranchProduct>();
    public DbSet<MenuBranchProductSize> MenuBranchProductSizes => Set<MenuBranchProductSize>();
    public DbSet<ItemCostHistory> ItemCostHistories => Set<ItemCostHistory>();

    // 2026-12-01: POS «نقطة البيع» (inventory phase 4).
    public DbSet<BranchAudit.Domain.Pos.PosOrder> PosOrders => Set<BranchAudit.Domain.Pos.PosOrder>();
    public DbSet<BranchAudit.Domain.Pos.PosOrderLine> PosOrderLines => Set<BranchAudit.Domain.Pos.PosOrderLine>();
    public DbSet<BranchAudit.Domain.Pos.PosPayment> PosPayments => Set<BranchAudit.Domain.Pos.PosPayment>();
    public DbSet<BranchAudit.Domain.Pos.PosSequence> PosSequences => Set<BranchAudit.Domain.Pos.PosSequence>();
    public DbSet<BranchAudit.Domain.Pos.PosSettings> PosSettings => Set<BranchAudit.Domain.Pos.PosSettings>();
    public DbSet<BranchAudit.Domain.Pos.PosBranchSetting> PosBranchSettings => Set<BranchAudit.Domain.Pos.PosBranchSetting>();
    public DbSet<BranchAudit.Domain.Pos.PosShiftClose> PosShiftCloses => Set<BranchAudit.Domain.Pos.PosShiftClose>();

    // 2026-10-09 — TEMPORARY «إعادة الزيارة»: see IApplicationDbContext.BeginTransactionAsync.
    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        System.Data.IsolationLevel isolationLevel, CancellationToken cancellationToken = default) =>
        Database.BeginTransactionAsync(isolationLevel, cancellationToken);

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // لازم تتنادى الأول عشان جداول Identity تتبني صح

        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}
