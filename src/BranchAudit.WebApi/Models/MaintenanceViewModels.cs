using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-10-06: Maintenance module («الصيانة»), phase 1 — WorkOrders, MaintenanceApprovals, Assets, Suppliers.

public class MaintenanceOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

// ---------- Work orders list ----------

public class WorkOrdersIndexViewModel
{
    public List<WorkOrderRow> Rows { get; set; } = new();

    public WorkOrderStage? FilterStage { get; set; }
    public int? FilterBranchId { get; set; }
    public WorkOrderPriority? FilterPriority { get; set; }
    public bool FilterOverdue { get; set; }

    public List<MaintenanceOption> Branches { get; set; } = new();

    // KPI row — counts over everything the caller can see (not the filtered list).
    public int OpenCount { get; set; }
    public int OverdueCount { get; set; }
    public int AwaitingApprovalCount { get; set; }
    public int InExecutionCount { get; set; }

    public MaintenanceSettings Settings { get; set; } = new();
}

public class WorkOrderRow
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string? CategoryName { get; set; }
    public string? AssetLabel { get; set; }
    public string? ExecutorName { get; set; }
    public WorkOrderPriority Priority { get; set; }
    public WorkOrderStage Stage { get; set; }
    public bool IsWaitingForParts { get; set; }
    public DateTime SlaDueAt { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Total of the live (nominated or approved) quotation, if any.</summary>
    public decimal? LiveQuotationTotal { get; set; }

    /// <summary>2026-10-06 (phase 2): stage 6/7 on a branch with no active BranchManager — stage 7 is blocked.</summary>
    public bool BranchHasNoManager { get; set; }
    public int BranchId { get; set; }
}

// ---------- Work order details ----------

/// <summary>2026-10-07: one row of the ticket's status log, shown on work-order details.</summary>
public class WorkOrderTicketLogRow
{
    public BranchAudit.Domain.Enums.TicketStatus Status { get; set; }
    public DateTime ChangedAt { get; set; }
    public string ChangedByName { get; set; } = string.Empty;
    public string? Notes { get; set; }
}

public class WorkOrderDetailsViewModel
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public int BranchId { get; set; }
    public string? TicketDescription { get; set; }

    // 2026-10-07: everything the MaintenanceManager needs from the ticket, here — it has no ticket pages anymore.
    public DateTime TicketCreatedAt { get; set; }
    public BranchAudit.Domain.Enums.TicketStatus TicketStatus { get; set; }
    public BranchAudit.Domain.Enums.SeverityLevel TicketSeverity { get; set; }
    public DateTime? TicketDueDate { get; set; }
    public List<WorkOrderTicketLogRow> TicketLog { get; set; } = new();

    /// <summary>ViewTickets — only then is «من التذكرة #N» a link (the MaintenanceManager gets plain text).</summary>
    public bool CanViewTicket { get; set; }

    public WorkOrderPriority Priority { get; set; }
    public WorkOrderStage Stage { get; set; }
    public bool IsWaitingForParts { get; set; }

    /// <summary>2026-10-07: created later by «إنشاء أوامر العمل الناقصة» (SLA counted from then).</summary>
    public bool IsBackfilled { get; set; }
    public DateTime SlaDueAt { get; set; }
    public int SlaHours { get; set; }
    public DateTime CreatedAt { get; set; }

    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public int? AssetId { get; set; }
    public string? AssetLabel { get; set; }
    public string? ExecutorName { get; set; }
    public string ReporterName { get; set; } = string.Empty;
    public string? ReporterRole { get; set; }

    public string? AssessmentNotes { get; set; }
    public bool NoCost { get; set; }
    public string? NoCostReason { get; set; }
    public DateTime? ExecutionStartedAt { get; set; }

    public List<WorkOrderTimelineItem> Timeline { get; set; } = new();
    public List<string> BeforePhotos { get; set; } = new();
    public List<QuotationRow> Quotations { get; set; } = new();

    /// <summary>ManageWorkOrders (MaintenanceManager).</summary>
    public bool CanManage { get; set; }

    /// <summary>ApproveMaintenanceSpend (OperationsManager or, since 2026-10-07, QualityManager).</summary>
    public bool CanApprove { get; set; }
    /// <summary>2026-10-07: ManageMaintenanceFinance (OperationsManager only) — «تسجيل كمدفوعة».</summary>
    public bool CanMarkPaid { get; set; }

    // ---- 2026-10-06: phase 2 (stages 6–8) ----
    public List<MaintenanceAttachment> AfterPhotos { get; set; } = new();
    public List<WorkOrderInvoiceRow> Invoices { get; set; } = new();
    public decimal? ApprovedQuotationTotal { get; set; }
    /// <summary>Sum of the non-rejected invoices.</summary>
    public decimal InvoicesTotal { get; set; }
    public decimal? VariancePercent { get; set; }
    public bool InvoicesAllowClosing { get; set; }

    public bool CanEditAfterPhotos { get; set; }
    public bool CanUploadInvoice { get; set; }
    /// <summary>ValidateTickets (QualityManager / OperationsManager) — close / reopen at stage 8.</summary>
    public bool CanValidate { get; set; }
    /// <summary>Stages 6–7 on a branch with no active BranchManager (stage 7 blocked).</summary>
    public bool BranchHasNoManager { get; set; }

    public DateTime? ExecutionCompletedAt { get; set; }
    public DateTime? SubmittedToBranchAt { get; set; }
    public string? BranchConfirmedByName { get; set; }
    public DateTime? BranchConfirmedAt { get; set; }
    public string? BranchRejectionReason { get; set; }
    public DateTime? BranchRejectedAt { get; set; }
    public string? ClosedByName { get; set; }
    public string? ClosedByRole { get; set; }
    public DateTime? ClosedAt { get; set; }

    // Form data for the Maintenance Manager's actions.
    public List<MaintenanceOption> Categories { get; set; } = new();
    public List<MaintenanceOption> BranchAssets { get; set; } = new();
    public List<MaintenanceOption> Suppliers { get; set; } = new();
    public List<MaintenanceOption> InternalSuppliers { get; set; } = new();

    public MaintenanceSettings Settings { get; set; } = new();
}

public class MaintenanceAttachment
{
    public int Id { get; set; }
    public string Url { get; set; } = string.Empty;
}

public class WorkOrderInvoiceRow
{
    public int Id { get; set; }
    public string? InvoiceNumber { get; set; }
    public string? SupplierName { get; set; }
    public decimal? PreTaxAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal Total { get; set; }
    public InvoiceStatus Status { get; set; }
    public decimal? VariancePercent { get; set; }
    public string? VarianceReason { get; set; }
    public string? RejectionReason { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    /// <summary>2026-10-07: latest approve/reject (MaintenanceApprovalLog) — «اعتمده/رفضه: {name} · {role}».</summary>
    public MaintenanceDecision? Decision { get; set; }
}

public enum TimelineState
{
    Pending = 0,
    Current = 1,
    Done = 2,
    Skipped = 3
}

public class WorkOrderTimelineItem
{
    public int Number { get; set; }
    public WorkOrderStage Stage { get; set; }
    public string Label { get; set; } = string.Empty;
    public TimelineState State { get; set; }
    public string? Meta { get; set; }
}

public class QuotationRow
{
    public int Id { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public SupplierKind SupplierKind { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal PreTaxAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public string? WarrantyText { get; set; }
    public string? FileUrl { get; set; }
    public QuotationStatus Status { get; set; }
    public string? DecisionReason { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>2026-10-07: latest approve/reject (MaintenanceApprovalLog) — «اعتمده/رفضه: {name} · {role}».</summary>
    public MaintenanceDecision? Decision { get; set; }
}

// ---------- Approval queue (Operations Manager or, since 2026-10-07, Quality Manager) ----------

public class MaintenanceApprovalsViewModel
{
    public List<PendingQuotationRow> Pending { get; set; } = new();
    /// <summary>2026-10-06 (phase 2): invoices waiting for approval.</summary>
    public List<PendingInvoiceRow> PendingInvoices { get; set; } = new();
    public List<ApprovalHistoryRow> History { get; set; } = new();
    public MaintenanceSettings Settings { get; set; } = new();
}

public class PendingQuotationRow
{
    public int QuotationId { get; set; }
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public WorkOrderPriority Priority { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal PreTaxAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public string? WarrantyText { get; set; }
    public string? FileUrl { get; set; }
    public DateTime? NominatedAt { get; set; }

    /// <summary>How many quotations were collected for this work order (context for the decision).</summary>
    public int QuotationCount { get; set; }
}

public class ApprovalHistoryRow
{
    public DateTime At { get; set; }
    public MaintenanceApprovalAction Action { get; set; }
    public MaintenanceApprovalEntity EntityType { get; set; }
    public decimal Amount { get; set; }
    public string? Reason { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public int? WorkOrderId { get; set; }
    public int? TicketId { get; set; }
    public string? WorkOrderTitle { get; set; }
}

// ---------- Assets ----------

public class AssetsIndexViewModel
{
    public List<AssetRow> Assets { get; set; } = new();
    public List<MaintenanceOption> Branches { get; set; } = new();
    public int? FilterBranchId { get; set; }
    public string? Search { get; set; }
    public MaintenanceSettings Settings { get; set; } = new();
}

public class AssetRow
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int? PurchaseYear { get; set; }
    public AssetStatus Status { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    public decimal? ReplacementCost { get; set; }
    public bool IsActive { get; set; }
}

public class AssetFormViewModel
{
    public int? Id { get; set; }
    public int BranchId { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public int? PurchaseYear { get; set; }
    public AssetStatus Status { get; set; } = AssetStatus.Good;
    public DateOnly? WarrantyUntil { get; set; }
    public decimal? ReplacementCost { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public List<MaintenanceOption> Branches { get; set; } = new();
    public List<MaintenanceOption> Categories { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
    public MaintenanceSettings Settings { get; set; } = new();
}

// ---------- Suppliers ----------

public class SuppliersIndexViewModel
{
    public List<SupplierRow> Suppliers { get; set; } = new();
}

public class SupplierRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public SupplierKind Kind { get; set; }
    public string? Phone { get; set; }
    public bool IsVatRegistered { get; set; }
    public bool IsActive { get; set; }
    public int QuotationCount { get; set; }
}

public class SupplierFormViewModel
{
    public int? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public SupplierKind Kind { get; set; } = SupplierKind.External;
    public string? Phone { get; set; }
    public bool IsVatRegistered { get; set; } = true;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public List<string> ErrorMessages { get; set; } = new();
}

// ---------- 2026-10-06 (phase 2): maintenance invoices page ----------

public class MaintenanceInvoicesViewModel
{
    public List<MaintenanceInvoiceRow> Rows { get; set; } = new();

    public InvoiceStatus? FilterStatus { get; set; }
    public string? Search { get; set; }
    public int? FilterBranchId { get; set; }
    public int? FilterSupplierId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    public List<MaintenanceOption> Branches { get; set; } = new();
    public List<MaintenanceOption> Suppliers { get; set; } = new();

    // Stat boxes (over everything the caller can see).
    public int PendingCount { get; set; }
    public decimal PendingTotal { get; set; }
    public int ApprovedUnpaidCount { get; set; }
    public decimal ApprovedUnpaidTotal { get; set; }
    public int PaidThisMonthCount { get; set; }
    public decimal PaidThisMonthTotal { get; set; }

    /// <summary>ManageWorkOrders — the upload drawer + resubmit.</summary>
    public bool CanUpload { get; set; }
    /// <summary>ApproveMaintenanceSpend — approve / reject (Ops or, since 2026-10-07, QM).</summary>
    public bool CanApprove { get; set; }
    /// <summary>2026-10-07: ManageMaintenanceFinance (OperationsManager only) — mark paid.</summary>
    public bool CanMarkPaid { get; set; }

    public List<InvoiceDrawerWorkOrder> UploadableWorkOrders { get; set; } = new();
    public List<InvoiceDrawerSupplier> DrawerSuppliers { get; set; } = new();
    /// <summary>?newInvoiceFor= — open the drawer with this work order selected (link from WorkOrders/Details).</summary>
    public int? OpenForWorkOrderId { get; set; }

    public MaintenanceSettings Settings { get; set; } = new();
}

public class MaintenanceInvoiceRow
{
    public int Id { get; set; }
    public string? InvoiceNumber { get; set; }
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public int TicketId { get; set; }
    public int? WorkOrderId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? CategoryName { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal? PreTaxAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal Total { get; set; }
    public InvoiceStatus Status { get; set; }
    public decimal? VariancePercent { get; set; }
    public string? VarianceReason { get; set; }
    public string? RejectionReason { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public DateTime? PaidAt { get; set; }
    public bool WorkOrderClosed { get; set; }
    /// <summary>2026-10-07: latest approve/reject (MaintenanceApprovalLog); null for old resolve-form invoices.</summary>
    public MaintenanceDecision? Decision { get; set; }

    /// <summary>For the resubmit drawer's live variance check.</summary>
    public decimal? QuotationTotal { get; set; }
    public decimal OtherInvoicesTotal { get; set; }

    /// <summary>An old resolve-form invoice (no work order).</summary>
    public bool IsLegacy => WorkOrderId is null;
}

public class InvoiceDrawerWorkOrder
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public decimal QuotationTotal { get; set; }
    public int QuotationSupplierId { get; set; }
    /// <summary>Non-rejected invoices already on the work order.</summary>
    public decimal OtherInvoicesTotal { get; set; }
}

public class InvoiceDrawerSupplier
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsVatRegistered { get; set; }
}

/// <summary>Posted by the upload / resubmit drawer.</summary>
public class InvoiceInputModel
{
    public int? WorkOrderId { get; set; }
    public int? SupplierId { get; set; }
    public string? InvoiceNumber { get; set; }
    public decimal? PreTaxAmount { get; set; }
    /// <summary>Empty = default from settings (0 for a non-VAT-registered supplier).</summary>
    public decimal? VatAmount { get; set; }
    public string? VarianceReason { get; set; }
    public IFormFile? File { get; set; }
}

public class PendingInvoiceRow
{
    public int InvoiceId { get; set; }
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public decimal? PreTaxAmount { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal Total { get; set; }
    public decimal? QuotationTotal { get; set; }
    public decimal? VariancePercent { get; set; }
    public string? VarianceReason { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }
    public bool IsResubmission { get; set; }
}

// ---------- 2026-10-06 (phase 3): branches & assets page (design C) ----------

public class MaintenanceBranchesViewModel
{
    /// <summary>Every active branch: this month's spend + open work orders, highest spend first.</summary>
    public List<BranchAudit.WebApi.Services.BranchMaintenanceSummary> Branches { get; set; } = new();

    public int? SelectedBranchId { get; set; }
    public string? SelectedBranchName { get; set; }
    public string? BranchManagerName { get; set; }
    public int AssetCount { get; set; }
    public BranchAudit.WebApi.Services.BranchMaintenanceStats? Stats { get; set; }

    /// <summary>assets | history | invoices («الصيانة الدورية» is not built — no data behind it).</summary>
    public string Tab { get; set; } = "assets";

    public List<BranchAudit.WebApi.Services.AssetMaintenanceMetrics> Assets { get; set; } = new();
    public List<WorkOrderRow> WorkOrders { get; set; } = new();
    public List<MaintenanceInvoiceRow> Invoices { get; set; } = new();

    /// <summary>ManageWorkOrders — «إضافة أصل» / edit links.</summary>
    public bool CanManage { get; set; }
    /// <summary>Tickets/Branch is reachable for this branch (ViewTickets + branch access).</summary>
    public bool CanViewBranchTickets { get; set; }

    public MaintenanceSettings Settings { get; set; } = new();
}

public class MaintenanceAssetDetailsViewModel
{
    public BranchAudit.WebApi.Services.AssetMaintenanceMetrics Metrics { get; set; } = new();
    public string BranchName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public List<WorkOrderRow> WorkOrders { get; set; } = new();
    public List<MaintenanceInvoiceRow> Invoices { get; set; } = new();
    public bool CanManage { get; set; }
    public MaintenanceSettings Settings { get; set; } = new();
}

// ---------- 2026-10-06 (phase 4): maintenance home (design A) + settings ----------

public class MaintenanceHomeViewModel
{
    public string FirstName { get; set; } = string.Empty;
    public bool IsMorning { get; set; }
    public DateOnly Today { get; set; }
    public BranchAudit.WebApi.Services.MaintenancePeriod Period { get; set; }

    /// <summary>ManageWorkOrders (the MaintenanceManager) / ApproveMaintenanceSpend (Ops, QM since 2026-10-07) / ValidateTickets (QM, Ops).</summary>
    public bool IsMaintenanceManager { get; set; }
    public bool CanApprove { get; set; }
    /// <summary>2026-10-07: ManageMaintenanceFinance (Ops only) — the spend card opens the settings to set a missing budget.</summary>
    public bool CanManageFinance { get; set; }
    public bool CanValidate { get; set; }

    /// <summary>2026-10-07: IDepartmentSetupService maintenance warnings (QM / Ops / MaintenanceManager only).</summary>
    public List<string> SetupWarnings { get; set; } = new();
    public bool CanManageDepartments { get; set; }

    /// <summary>2026-10-07: BackfillWorkOrders (QM, Ops) + how many tickets currently lack a work order.</summary>
    public bool CanBackfill { get; set; }
    public int BackfillCount { get; set; }

    // SLA compliance — always this month (top line + ring).
    public int SlaOnTime { get; set; }
    public int SlaTotal { get; set; }
    public int? SlaPercent => SlaTotal == 0 ? null : (int)Math.Round(100.0 * SlaOnTime / SlaTotal);

    /// <summary>The greeting card's action line — only the non-zero items, for the viewer's own role.</summary>
    public List<HomeActionItem> ActionItems { get; set; } = new();

    /// <summary>2026-10-07: «مهامي» (MaintenanceManager only) — top open tasks + counts over ALL open ones.</summary>
    public List<HomeTaskRow> MyTasks { get; set; } = new();
    public int MyTasksOpen { get; set; }
    public int MyTasksOverdue { get; set; }
    public int MyTasksNew { get; set; }

    // Cards — "now".
    public int OpenNow { get; set; }
    /// <summary>Open a week ago (null = no work order existed then → the change line is hidden).</summary>
    public int? OpenWeekAgo { get; set; }
    public int OverdueTotal { get; set; }
    public int OverdueUrgent { get; set; }
    public int AwaitingQuotations { get; set; }
    public int AwaitingInvoices { get; set; }

    // Cards — period.
    public decimal PeriodSpend { get; set; }
    /// <summary>This month's budget, only when the period is the month and a budget is set.</summary>
    public decimal? MonthBudget { get; set; }
    public double? AverageRepairHours { get; set; }
    public int? RepairTargetHours { get; set; }

    // Sections.
    public List<HomeWorkRow> Worklist { get; set; } = new();
    public int OpenTotalForWorklist { get; set; }
    public List<HomeBranchSpend> BranchSpend { get; set; } = new();
    public decimal SpendPaid { get; set; }
    public decimal SpendApprovedUnpaid { get; set; }
    public List<HomePendingInvoice> PendingInvoices { get; set; } = new();
    public List<BranchAudit.WebApi.Services.AssetMaintenanceMetrics> Recurring { get; set; } = new();
    public Dictionary<int, string> BranchNames { get; set; } = new();

    public MaintenanceSettings Settings { get; set; } = new();
}

/// <summary>2026-10-07: one open task (WorkTask, Pending) assigned to the MaintenanceManager — «مهامي» card.</summary>
public class HomeTaskRow
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? AssignedByName { get; set; }
    public DateOnly? DueDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsOverdue { get; set; }
    public bool IsDueToday { get; set; }
    public bool IsNew { get; set; }
}

public class HomeActionItem
{
    public string Text { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    /// <summary>--rgb-* token for the dot.</summary>
    public string Tone { get; set; } = "--rgb-warning";
}

public class HomeWorkRow
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? CategoryName { get; set; }
    public WorkOrderPriority Priority { get; set; }
    public WorkOrderStage Stage { get; set; }
    public bool IsWaitingForParts { get; set; }
    public string? ExecutorName { get; set; }
    public DateTime SlaDueAt { get; set; }
    /// <summary>Non-rejected invoices if any, else the nominated/approved quotation total.</summary>
    public decimal? Cost { get; set; }
}

public class HomeBranchSpend
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public class HomePendingInvoice
{
    public int InvoiceId { get; set; }
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public decimal Amount { get; set; }
    public decimal? VariancePercent { get; set; }
}

public class MaintenanceSettingsPageViewModel
{
    public MaintenanceSettings Settings { get; set; } = new();
    /// <summary>ApproveMaintenanceSpend (OperationsManager) — everyone else sees the page read-only.</summary>
    public bool CanEdit { get; set; }
    public List<MaintenanceBudgetRow> Budgets { get; set; } = new();
    public List<SettingsChangeRow> Changes { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class MaintenanceBudgetRow
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal? Amount { get; set; }
    /// <summary>The month is over → read-only.</summary>
    public bool IsPast { get; set; }
    public bool IsCurrent { get; set; }
    /// <summary>Spend of that month (shared definition), shown next to the budget for past/current months.</summary>
    public decimal? Spend { get; set; }
}

public class SettingsChangeRow
{
    public DateTime ChangedAt { get; set; }
    public string Field { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string ChangedByName { get; set; } = string.Empty;
}

// ---------- 2026-10-06 (phase 5): maintenance & spending report ----------

public class MaintenanceReportViewModel
{
    public BranchAudit.WebApi.Services.MaintenanceReportPeriod Period { get; set; } = new();
    public int? BranchId { get; set; }
    public string? BranchName { get; set; }
    public List<MaintenanceOption> Branches { get; set; } = new();
    public MaintenanceSettings Settings { get; set; } = new();

    /// <summary>«أكتوبر 2026» / «الأسبوع 2026-10-03 – 2026-10-09» / «2026-09-01 – 2026-09-30».</summary>
    public string Title => Period.Kind switch
    {
        "month" => new DateTime(Period.From.Year, Period.From.Month, 1).ToString("MMMM yyyy", QmDashboardFormat.DisplayCulture),
        "week" => BranchAudit.WebApi.Localization.UiText.T("الأسبوع {0} – {1}", Period.From.ToString("yyyy-MM-dd"), Period.To.ToString("yyyy-MM-dd")),
        _ => $"{Period.From:yyyy-MM-dd} – {Period.To:yyyy-MM-dd}"
    };

    // KPIs (+ previous period of the same length; null = no data then → no change shown)
    public decimal Spend { get; set; }
    public decimal? PrevSpend { get; set; }
    public int Closed { get; set; }
    public int? PrevClosed { get; set; }
    public int SlaOnTime { get; set; }
    public int SlaTotal { get; set; }
    public int? SlaPercent => SlaTotal == 0 ? null : (int)Math.Round(100.0 * SlaOnTime / SlaTotal);
    public int? PrevSlaPercent { get; set; }
    public int? SlaTarget { get; set; }
    public decimal? AverageCost { get; set; }
    public decimal? PrevAverageCost { get; set; }
    /// <summary>Recurring-failure assets now (rolling 90 days — the shared rule; no previous-period value exists).</summary>
    public List<BranchAudit.WebApi.Services.AssetMaintenanceMetrics> Recurring { get; set; } = new();

    // Sections
    public List<BranchAudit.WebApi.Services.MonthSpend> Monthly { get; set; } = new();
    public List<HomeBranchSpend> ByBranch { get; set; } = new();
    public HomeBranchSpend? TopBranch { get; set; }
    public int TopBranchShare { get; set; }
    public BranchAudit.WebApi.Services.WorkOrderSpend? TopBranchWorkOrder { get; set; }
    public List<BranchAudit.WebApi.Services.CategorySpend> ByCategory { get; set; } = new();
    public List<BranchAudit.WebApi.Services.WorkOrderSpend> Top { get; set; } = new();
    public List<BranchAudit.WebApi.Services.SupplierPerformance> Suppliers { get; set; } = new();
    public List<string> Recommendations { get; set; } = new();
}

// ---- 2026-10-07: «إنشاء أوامر العمل الناقصة» (WorkOrdersController.Backfill) ----

public class WorkOrderBackfillViewModel
{
    /// <summary>Tickets routed to a maintenance department, Open/InProgress/Reopened, with no work order.</summary>
    public List<WorkOrderBackfillRow> Rows { get; set; } = new();

    /// <summary>The department flagged IsMaintenance (null = none — nothing can be backfilled).</summary>
    public string? MaintenanceDepartmentName { get; set; }
    public bool MaintenanceDepartmentActive { get; set; }
}

public class WorkOrderBackfillRow
{
    public int TicketId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public BranchAudit.Domain.Enums.TicketStatus Status { get; set; }
    public BranchAudit.Domain.Enums.SeverityLevel Severity { get; set; }
    public string? Description { get; set; }

    /// <summary>The SLA the new work order will get (from now), from the ticket's severity.</summary>
    public int SlaHours { get; set; }
}
