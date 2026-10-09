using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-06 (maintenance phase 3): the ONE place that computes maintenance numbers — used by the branches &amp;
/// assets page now and meant for the maintenance home (phase 4) and reports (phase 5), so all three show the same
/// figures. Every method takes the caller's already-scoped work orders (IWorkOrderService.ScopedAsync).
/// The definitions below are copied into MemoryClaude/maintenance-module-plan.md → "Metric definitions".
///
/// - Spend (period) = Σ Invoice.Amount (total incl. VAT) of MAINTENANCE invoices (WorkOrderId set) with status
///   Approved or Paid, by invoice date. There is no separate invoice-date column: the invoice date is the upload
///   date (Invoice.CreatedAt), periods are business-local (AppClock). Old resolve-form invoices are not counted.
/// - Month = from the 1st of the current business month; year-to-date = from 1 January.
/// - Open work orders = Stage != Closed.
/// - Average repair time (hours) = average of (ExecutionCompletedAt − CreatedAt) over CLOSED work orders whose
///   ClosedAt falls in the period (the page uses year-to-date). Null when there are none.
/// - Per asset: work orders in the last 12 months (created ≥ now − 12 months, any stage) and repair cost in the
///   last 12 months (Approved/Paid invoices of the asset's work orders with invoice date in that window).
/// - Recurring failure = ≥ 3 work orders on the same asset created in the last 90 days (rolling, from now).
/// - Computed asset status (not stored; Asset.Status «خارج الخدمة» still wins when set by hand):
///   حرج = recurring failure, OR replacement cost filled and 12-month repair cost ≥ 60% of it;
///   يحتاج متابعة = an open work order on the asset, OR ≥ 2 work orders in the last 90 days;
///   سليم = otherwise.
/// - Work orders without an asset = work orders past the assessment (Stage ≥ Quotation) with AssetId null.
/// </summary>
public interface IMaintenanceMetricsService
{
    Task<List<BranchMaintenanceSummary>> BranchSummariesAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default);
    Task<BranchMaintenanceStats> BranchStatsAsync(IQueryable<WorkOrder> scope, int branchId, CancellationToken ct = default);
    Task<List<AssetMaintenanceMetrics>> AssetMetricsAsync(IQueryable<WorkOrder> scope, int? branchId, CancellationToken ct = default);
    /// <summary>Recurring-failure assets (for the asset rows now and the home «أعطال متكررة» card in phase 4).</summary>
    Task<List<AssetMaintenanceMetrics>> RecurringAssetsAsync(IQueryable<WorkOrder> scope, int? branchId = null, CancellationToken ct = default);
    Task<decimal> SpendAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);
    Task<double?> AverageRepairHoursAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    // ---- 2026-10-06: phase 4 (maintenance home) ----

    /// <summary>
    /// SLA compliance = of the work orders whose SLA clock stopped (ExecutionCompletedAt) in the period, how many
    /// stopped on or before their SlaDueAt. Total = 0 → no percentage.
    /// </summary>
    Task<(int OnTime, int Total)> SlaComplianceAsync(IQueryable<WorkOrder> scope, DateTime fromUtc, DateTime toUtc, int? branchId = null, CancellationToken ct = default);

    /// <summary>Open work orders right now (Stage != Closed) — same rule as BranchStatsAsync.OpenWorkOrders.</summary>
    Task<int> OpenNowAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default);

    /// <summary>
    /// Work orders that were open at a past moment: created before it and not closed yet at it (ClosedAt null or
    /// later). Null when no work order existed before that moment (= "no data for last week").
    /// </summary>
    Task<int?> OpenAtAsync(IQueryable<WorkOrder> scope, DateTime atUtc, CancellationToken ct = default);

    /// <summary>Overdue now = SLA still running (stage ≤ Execution) and SlaDueAt passed; + how many of them are Urgent.</summary>
    Task<(int Total, int Urgent)> OverdueNowAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default);

    /// <summary>Waiting for approval now (OperationsManager or QualityManager): nominated quotations (stage 4) + pending maintenance invoices.</summary>
    Task<(int Quotations, int Invoices)> AwaitingOperationsAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default);

    /// <summary>2026-10-07: the rows behind AwaitingOperationsAsync's first number — nominated quotations at stage 4 (the decision inbox lists them).</summary>
    IQueryable<Quotation> AwaitingQuotations(IQueryable<WorkOrder> scope);

    /// <summary>2026-10-07: the rows behind AwaitingOperationsAsync's second number — PendingApproval maintenance invoices.</summary>
    IQueryable<Invoice> AwaitingInvoices(IQueryable<WorkOrder> scope);

    /// <summary>
    /// 2026-10-07: approved maintenance invoices not marked paid yet, of ANY date («مستنية الدفع», the «دفع» tab). Old
    /// resolve-form invoices (no work order) are left out — they are Approved by default and were never a payment queue.
    /// </summary>
    IQueryable<Invoice> ApprovedUnpaidInvoices(IQueryable<WorkOrder> scope);

    Task<(int Count, decimal Total)> ApprovedUnpaidAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default);

    /// <summary>
    /// 2026-10-07: «متوسط وقت اعتمادك» — the user's own quotation/invoice approve/reject decisions in the period
    /// (MaintenanceApprovalLog.At), each measured from its submission: the latest Nominated (quotation) or
    /// Submitted/Resubmitted (invoice) log of the same row at or before the decision. Decisions without a submission
    /// log are skipped. Average in hours; null when there are none.
    /// </summary>
    Task<(double? AverageHours, int Decisions)> ApproverDecisionHoursAsync(string userId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    /// <summary>The period's spend split: Paid vs Approved-not-paid (same invoices and dates as SpendAsync; sum = SpendAsync).</summary>
    Task<(decimal Paid, decimal ApprovedUnpaid)> SpendBreakdownAsync(IQueryable<WorkOrder> scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    /// <summary>Spend per branch for the period (same definition as SpendAsync), keyed by BranchId; branches with 0 are absent.</summary>
    Task<Dictionary<int, decimal>> SpendByBranchAsync(IQueryable<WorkOrder> scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    /// <summary>The company-wide maintenance budget of a month, or null when none is set.</summary>
    Task<decimal?> MonthBudgetAsync(int year, int month, CancellationToken ct = default);

    // ---- 2026-10-06: phase 5 (report) ----

    /// <summary>Work orders closed (ClosedAt) in the period.</summary>
    Task<int> ClosedCountAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    /// <summary>Distinct work orders that have ≥ 1 counted invoice (Approved/Paid) dated in the period — the divisor of «متوسط تكلفة الأمر».</summary>
    Task<int> SpentWorkOrderCountAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    /// <summary>Spend per business month for the <paramref name="months"/> months ending with <paramref name="lastMonth"/>; months with 0 are left out.</summary>
    Task<List<MonthSpend>> MonthlySpendAsync(IQueryable<WorkOrder> scope, int? branchId, DateOnly lastMonth, int months, CancellationToken ct = default);

    /// <summary>Spend per maintenance category (work order's category; none → CategoryId null).</summary>
    Task<List<CategorySpend>> SpendByCategoryAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);

    /// <summary>The most expensive work orders of the period (Σ counted invoices dated in the period).</summary>
    Task<List<WorkOrderSpend>> TopWorkOrdersAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, int take, CancellationToken ct = default);

    /// <summary>
    /// Supplier performance: per executor supplier, the work orders whose execution was completed in the period
    /// (ExecutionCompletedAt) and how many of them on or before their SlaDueAt; plus the supplier's counted invoices
    /// dated in the period (by Invoice.SupplierId).
    /// </summary>
    Task<List<SupplierPerformance>> SupplierPerformanceAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);
}

public class MonthSpend
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Amount { get; set; }
}

public class CategorySpend
{
    public int? CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public class WorkOrderSpend
{
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? AssetName { get; set; }
    public decimal Amount { get; set; }
}

public class SupplierPerformance
{
    public int SupplierId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CompletedWorkOrders { get; set; }
    public int OnTime { get; set; }
    public decimal Spend { get; set; }
    public int? SlaPercent => CompletedWorkOrders == 0 ? null : (int)Math.Round(100.0 * OnTime / CompletedWorkOrders);
}

/// <summary>2026-10-06 (phase 4): the home's period switch.</summary>
public enum MaintenancePeriod
{
    Month = 0,
    Week = 1,
    Today = 2
}

public class BranchMaintenanceSummary
{
    public int BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal MonthSpend { get; set; }
    public int OpenWorkOrders { get; set; }
}

public class BranchMaintenanceStats
{
    public decimal MonthSpend { get; set; }
    public decimal YearSpend { get; set; }
    public int OpenWorkOrders { get; set; }
    public double? AverageRepairHours { get; set; }
    /// <summary>How many closed work orders the average is over (shown so a one-off average isn't over-read).</summary>
    public int ClosedThisYear { get; set; }
    public int AssessedWorkOrders { get; set; }
    public int WorkOrdersWithoutAsset { get; set; }
}

public enum ComputedAssetStatus
{
    Good = 0,
    NeedsFollowUp = 1,
    Critical = 2,
    Retired = 3
}

public class AssetMaintenanceMetrics
{
    public int AssetId { get; set; }
    public int BranchId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int? PurchaseYear { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    public decimal? ReplacementCost { get; set; }
    public bool IsRetired { get; set; }

    public int WorkOrdersLast12Months { get; set; }
    public decimal RepairCostLast12Months { get; set; }
    public int WorkOrdersLast90Days { get; set; }
    public bool HasOpenWorkOrder { get; set; }

    public bool IsRecurring => WorkOrdersLast90Days >= MaintenanceMetricsService.RecurringThreshold;
    public bool RepairCostOverLimit => ReplacementCost is > 0
        && RepairCostLast12Months >= ReplacementCost.Value * MaintenanceMetricsService.ReplacementShare;

    public ComputedAssetStatus Status =>
        IsRetired ? ComputedAssetStatus.Retired
        : IsRecurring || RepairCostOverLimit ? ComputedAssetStatus.Critical
        : HasOpenWorkOrder || WorkOrdersLast90Days >= MaintenanceMetricsService.FollowUpThreshold ? ComputedAssetStatus.NeedsFollowUp
        : ComputedAssetStatus.Good;
}

public class MaintenanceMetricsService : IMaintenanceMetricsService
{
    public const int RecurringThreshold = 3;
    public const int FollowUpThreshold = 2;
    public const int RecurringWindowDays = 90;
    public const decimal ReplacementShare = 0.6m;

    private readonly IApplicationDbContext _context;

    public MaintenanceMetricsService(IApplicationDbContext context)
    {
        _context = context;
    }

    public static DateTime MonthStartUtc => AppClock.StartOfDayUtc(new DateOnly(AppClock.Today.Year, AppClock.Today.Month, 1));
    public static DateTime YearStartUtc => AppClock.StartOfDayUtc(new DateOnly(AppClock.Today.Year, 1, 1));

    /// <summary>Approved/Paid maintenance invoices of work orders in scope.</summary>
    private IQueryable<Invoice> CountedInvoices(IQueryable<WorkOrder> scope) =>
        _context.Invoices.Where(i => i.WorkOrderId != null
            && (i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.Paid)
            && scope.Any(w => w.Id == i.WorkOrderId));

    public async Task<decimal> SpendAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var q = CountedInvoices(scope).Where(i => i.CreatedAt >= fromUtc && i.CreatedAt < toUtc);
        if (branchId.HasValue)
            q = q.Where(i => i.Ticket.BranchId == branchId.Value);
        return await q.SumAsync(i => (decimal?)i.Amount, ct) ?? 0m;
    }

    public async Task<double?> AverageRepairHoursAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var q = scope.Where(w => w.Stage == WorkOrderStage.Closed && w.ExecutionCompletedAt != null
            && w.ClosedAt >= fromUtc && w.ClosedAt < toUtc);
        if (branchId.HasValue)
            q = q.Where(w => w.Ticket.BranchId == branchId.Value);
        var spans = await q.Select(w => new { w.CreatedAt, Done = w.ExecutionCompletedAt!.Value }).ToListAsync(ct);
        return spans.Count == 0 ? null : spans.Average(s => (s.Done - s.CreatedAt).TotalHours);
    }

    public async Task<List<BranchMaintenanceSummary>> BranchSummariesAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default)
    {
        // Same definition the home uses (SpendByBranchAsync), so both pages show the same month spend per branch.
        var spend = await SpendByBranchAsync(scope, MonthStartUtc, DateTime.UtcNow.AddMinutes(1), ct);
        var open = await scope
            .Where(w => w.Stage != WorkOrderStage.Closed)
            .GroupBy(w => w.Ticket.BranchId)
            .Select(g => new { BranchId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.BranchId, x => x.Count, ct);

        var branches = await _context.Branches.Where(b => b.IsActive)
            .Select(b => new { b.Id, b.Name, b.NameEn })
            .ToListAsync(ct);

        return branches
            .Select(b => new BranchMaintenanceSummary
            {
                BranchId = b.Id,
                Name = UiLanguage.Pick(b.Name, b.NameEn),
                MonthSpend = spend.GetValueOrDefault(b.Id),
                OpenWorkOrders = open.GetValueOrDefault(b.Id)
            })
            .OrderByDescending(b => b.MonthSpend)
            .ThenByDescending(b => b.OpenWorkOrders)
            .ThenBy(b => b.Name)
            .ToList();
    }

    public async Task<BranchMaintenanceStats> BranchStatsAsync(IQueryable<WorkOrder> scope, int branchId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var branchScope = scope.Where(w => w.Ticket.BranchId == branchId);
        var yearStart = YearStartUtc;

        return new BranchMaintenanceStats
        {
            MonthSpend = await SpendAsync(scope, branchId, MonthStartUtc, now.AddMinutes(1), ct),
            YearSpend = await SpendAsync(scope, branchId, yearStart, now.AddMinutes(1), ct),
            OpenWorkOrders = await branchScope.CountAsync(w => w.Stage != WorkOrderStage.Closed, ct),
            AverageRepairHours = await AverageRepairHoursAsync(scope, branchId, yearStart, now.AddMinutes(1), ct),
            ClosedThisYear = await branchScope.CountAsync(w => w.Stage == WorkOrderStage.Closed && w.ExecutionCompletedAt != null && w.ClosedAt >= yearStart, ct),
            AssessedWorkOrders = await branchScope.CountAsync(w => w.Stage != WorkOrderStage.TicketReceived && w.Stage != WorkOrderStage.Assessment, ct),
            WorkOrdersWithoutAsset = await branchScope.CountAsync(w => w.Stage != WorkOrderStage.TicketReceived && w.Stage != WorkOrderStage.Assessment && w.AssetId == null, ct)
        };
    }

    public async Task<List<AssetMaintenanceMetrics>> AssetMetricsAsync(IQueryable<WorkOrder> scope, int? branchId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var from12 = now.AddMonths(-12);
        var from90 = now.AddDays(-RecurringWindowDays);

        var assetQuery = _context.Assets.Where(a => a.IsActive);
        if (branchId.HasValue)
            assetQuery = assetQuery.Where(a => a.BranchId == branchId.Value);

        var assets = await assetQuery
            .OrderBy(a => a.Code)
            .Select(a => new AssetMaintenanceMetrics
            {
                AssetId = a.Id,
                BranchId = a.BranchId,
                Code = a.Code,
                Name = a.Name,
                CategoryName = UiLanguage.IsEnglish && a.Category.NameEn != null ? a.Category.NameEn : a.Category.Name,
                PurchaseYear = a.PurchaseYear,
                WarrantyUntil = a.WarrantyUntil,
                ReplacementCost = a.ReplacementCost,
                IsRetired = a.Status == AssetStatus.Retired
            })
            .ToListAsync(ct);
        if (assets.Count == 0)
            return assets;

        var assetIds = assets.Select(a => a.AssetId).ToList();
        var workOrders = await scope
            .Where(w => w.AssetId != null && assetIds.Contains(w.AssetId!.Value))
            .Select(w => new { AssetId = w.AssetId!.Value, w.CreatedAt, Open = w.Stage != WorkOrderStage.Closed })
            .ToListAsync(ct);
        var cost = await CountedInvoices(scope)
            .Where(i => i.CreatedAt >= from12 && i.WorkOrder!.AssetId != null && assetIds.Contains(i.WorkOrder.AssetId!.Value))
            .GroupBy(i => i.WorkOrder!.AssetId!.Value)
            .Select(g => new { AssetId = g.Key, Total = g.Sum(i => i.Amount) })
            .ToDictionaryAsync(x => x.AssetId, x => x.Total, ct);

        foreach (var a in assets)
        {
            var mine = workOrders.Where(w => w.AssetId == a.AssetId).ToList();
            a.WorkOrdersLast12Months = mine.Count(w => w.CreatedAt >= from12);
            a.WorkOrdersLast90Days = mine.Count(w => w.CreatedAt >= from90);
            a.HasOpenWorkOrder = mine.Any(w => w.Open);
            a.RepairCostLast12Months = cost.GetValueOrDefault(a.AssetId);
        }
        return assets;
    }

    /// <summary>
    /// Start of a period (UTC), from the app's existing business calendar — AppClock.Today / AppClock.WeekStart
    /// (whatever week start the app uses) / the 1st of the month. The period runs to "now".
    /// </summary>
    public static DateTime PeriodStartUtc(MaintenancePeriod period) => period switch
    {
        MaintenancePeriod.Today => AppClock.StartOfDayUtc(AppClock.Today),
        MaintenancePeriod.Week => AppClock.StartOfDayUtc(AppClock.WeekStart),
        _ => MonthStartUtc
    };

    /// <summary>Stages whose SLA clock still runs (written out so EF translates it to plain SQL).</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrder, bool>> SlaRunning = w =>
        w.Stage != WorkOrderStage.Completion && w.Stage != WorkOrderStage.BranchConfirmation
        && w.Stage != WorkOrderStage.Closure && w.Stage != WorkOrderStage.Closed;

    public async Task<(int OnTime, int Total)> SlaComplianceAsync(IQueryable<WorkOrder> scope, DateTime fromUtc, DateTime toUtc, int? branchId = null, CancellationToken ct = default)
    {
        var done = scope.Where(w => w.ExecutionCompletedAt != null && w.ExecutionCompletedAt >= fromUtc && w.ExecutionCompletedAt < toUtc);
        if (branchId.HasValue)
            done = done.Where(w => w.Ticket.BranchId == branchId.Value);
        var total = await done.CountAsync(ct);
        var onTime = total == 0 ? 0 : await done.CountAsync(w => w.ExecutionCompletedAt <= w.SlaDueAt, ct);
        return (onTime, total);
    }

    public Task<int> OpenNowAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default) =>
        scope.CountAsync(w => w.Stage != WorkOrderStage.Closed, ct);

    public async Task<int?> OpenAtAsync(IQueryable<WorkOrder> scope, DateTime atUtc, CancellationToken ct = default)
    {
        if (!await scope.AnyAsync(w => w.CreatedAt < atUtc, ct))
            return null;
        return await scope.CountAsync(w => w.CreatedAt < atUtc && (w.ClosedAt == null || w.ClosedAt >= atUtc), ct);
    }

    public async Task<(int Total, int Urgent)> OverdueNowAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var overdue = scope.Where(SlaRunning).Where(w => w.SlaDueAt < now);
        return (await overdue.CountAsync(ct), await overdue.CountAsync(w => w.Priority == WorkOrderPriority.Urgent, ct));
    }

    public async Task<(int Quotations, int Invoices)> AwaitingOperationsAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default) =>
        (await AwaitingQuotations(scope).CountAsync(ct), await AwaitingInvoices(scope).CountAsync(ct));

    public IQueryable<Quotation> AwaitingQuotations(IQueryable<WorkOrder> scope) =>
        _context.Quotations.Where(q => q.Status == QuotationStatus.Nominated
            && q.WorkOrder.Stage == WorkOrderStage.QuoteApproval && scope.Any(w => w.Id == q.WorkOrderId));

    public IQueryable<Invoice> AwaitingInvoices(IQueryable<WorkOrder> scope) =>
        _context.Invoices.Where(i => i.Status == InvoiceStatus.PendingApproval
            && i.WorkOrderId != null && scope.Any(w => w.Id == i.WorkOrderId));

    public IQueryable<Invoice> ApprovedUnpaidInvoices(IQueryable<WorkOrder> scope) =>
        _context.Invoices.Where(i => i.Status == InvoiceStatus.Approved
            && i.WorkOrderId != null && scope.Any(w => w.Id == i.WorkOrderId));

    public async Task<(int Count, decimal Total)> ApprovedUnpaidAsync(IQueryable<WorkOrder> scope, CancellationToken ct = default)
    {
        var q = ApprovedUnpaidInvoices(scope);
        return (await q.CountAsync(ct), await q.SumAsync(i => (decimal?)i.Amount, ct) ?? 0m);
    }

    public async Task<(double? AverageHours, int Decisions)> ApproverDecisionHoursAsync(string userId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var decisions = await _context.MaintenanceApprovalLogs.AsNoTracking()
            .Where(l => l.ActorUserId == userId && l.At >= fromUtc && l.At < toUtc
                && (l.Action == MaintenanceApprovalAction.Approved || l.Action == MaintenanceApprovalAction.Rejected)
                && (l.EntityType == MaintenanceApprovalEntity.Quotation || l.EntityType == MaintenanceApprovalEntity.Invoice))
            .Select(l => new { l.EntityType, l.EntityId, l.At })
            .ToListAsync(ct);
        if (decisions.Count == 0)
            return (null, 0);

        var quotationIds = decisions.Where(d => d.EntityType == MaintenanceApprovalEntity.Quotation).Select(d => d.EntityId).Distinct().ToList();
        var invoiceIds = decisions.Where(d => d.EntityType == MaintenanceApprovalEntity.Invoice).Select(d => d.EntityId).Distinct().ToList();
        var submissions = await _context.MaintenanceApprovalLogs.AsNoTracking()
            .Where(l => (l.EntityType == MaintenanceApprovalEntity.Quotation && l.Action == MaintenanceApprovalAction.Nominated && quotationIds.Contains(l.EntityId))
                || (l.EntityType == MaintenanceApprovalEntity.Invoice
                    && (l.Action == MaintenanceApprovalAction.Submitted || l.Action == MaintenanceApprovalAction.Resubmitted)
                    && invoiceIds.Contains(l.EntityId)))
            .Select(l => new { l.EntityType, l.EntityId, l.At })
            .ToListAsync(ct);

        var spans = decisions
            .Select(d => (d.At, Submitted: submissions
                .Where(s => s.EntityType == d.EntityType && s.EntityId == d.EntityId && s.At <= d.At)
                .Select(s => (DateTime?)s.At).Max()))
            .Where(x => x.Submitted.HasValue)
            .Select(x => (x.At - x.Submitted!.Value).TotalHours)
            .ToList();
        return spans.Count == 0 ? (null, 0) : (spans.Average(), spans.Count);
    }

    /// <summary>
    /// 2026-10-07: «تقدير آخر الشهر» — a linear projection, spend so far ÷ business days elapsed (today included) ×
    /// days in the month. Null in the first <see cref="ProjectionMinDays"/> days of the month (too early to mean anything).
    /// </summary>
    public static decimal? MonthEndProjection(decimal monthSpend, DateOnly today)
    {
        if (today.Day <= ProjectionMinDays)
            return null;
        var days = DateTime.DaysInMonth(today.Year, today.Month);
        return Math.Round(monthSpend / today.Day * days, 0);
    }

    public const int ProjectionMinDays = 3;

    public async Task<(decimal Paid, decimal ApprovedUnpaid)> SpendBreakdownAsync(IQueryable<WorkOrder> scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var q = CountedInvoices(scope).Where(i => i.CreatedAt >= fromUtc && i.CreatedAt < toUtc);
        var paid = await q.Where(i => i.Status == InvoiceStatus.Paid).SumAsync(i => (decimal?)i.Amount, ct) ?? 0m;
        var approved = await q.Where(i => i.Status == InvoiceStatus.Approved).SumAsync(i => (decimal?)i.Amount, ct) ?? 0m;
        return (paid, approved);
    }

    public async Task<Dictionary<int, decimal>> SpendByBranchAsync(IQueryable<WorkOrder> scope, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        await CountedInvoices(scope)
            .Where(i => i.CreatedAt >= fromUtc && i.CreatedAt < toUtc)
            .GroupBy(i => i.Ticket.BranchId)
            .Select(g => new { BranchId = g.Key, Total = g.Sum(i => i.Amount) })
            .ToDictionaryAsync(x => x.BranchId, x => x.Total, ct);

    public async Task<decimal?> MonthBudgetAsync(int year, int month, CancellationToken ct = default) =>
        await _context.MaintenanceBudgets.Where(b => b.Year == year && b.Month == month)
            .Select(b => (decimal?)b.Amount).FirstOrDefaultAsync(ct);

    /// <summary>Counted invoices dated in the period, optionally one branch.</summary>
    private IQueryable<Invoice> PeriodInvoices(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc)
    {
        var q = CountedInvoices(scope).Where(i => i.CreatedAt >= fromUtc && i.CreatedAt < toUtc);
        return branchId.HasValue ? q.Where(i => i.Ticket.BranchId == branchId.Value) : q;
    }

    public Task<int> ClosedCountAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var q = scope.Where(w => w.Stage == WorkOrderStage.Closed && w.ClosedAt >= fromUtc && w.ClosedAt < toUtc);
        if (branchId.HasValue)
            q = q.Where(w => w.Ticket.BranchId == branchId.Value);
        return q.CountAsync(ct);
    }

    public Task<int> SpentWorkOrderCountAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default) =>
        PeriodInvoices(scope, branchId, fromUtc, toUtc).Select(i => i.WorkOrderId).Distinct().CountAsync(ct);

    public async Task<List<MonthSpend>> MonthlySpendAsync(IQueryable<WorkOrder> scope, int? branchId, DateOnly lastMonth, int months, CancellationToken ct = default)
    {
        var result = new List<MonthSpend>();
        var last = new DateOnly(lastMonth.Year, lastMonth.Month, 1);
        for (var m = last.AddMonths(-(months - 1)); m <= last; m = m.AddMonths(1))
        {
            var amount = await SpendAsync(scope, branchId, AppClock.StartOfDayUtc(m), AppClock.StartOfDayUtc(m.AddMonths(1)), ct);
            if (amount > 0)
                result.Add(new MonthSpend { Year = m.Year, Month = m.Month, Amount = amount });
        }
        return result;
    }

    public async Task<List<CategorySpend>> SpendByCategoryAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var rows = await PeriodInvoices(scope, branchId, fromUtc, toUtc)
            .GroupBy(i => i.WorkOrder!.CategoryId)
            .Select(g => new { CategoryId = g.Key, Amount = g.Sum(i => i.Amount) })
            .ToListAsync(ct);
        var names = await _context.MaintenanceCategories
            .Select(c => new { c.Id, c.Name, c.NameEn })
            .ToDictionaryAsync(c => c.Id, c => UiLanguage.Pick(c.Name, c.NameEn), ct);
        return rows
            .Select(r => new CategorySpend
            {
                CategoryId = r.CategoryId,
                Name = r.CategoryId is int id && names.TryGetValue(id, out var n) ? n : UiText.T("غير مصنف"),
                Amount = r.Amount
            })
            .OrderByDescending(r => r.Amount)
            .ToList();
    }

    public async Task<List<WorkOrderSpend>> TopWorkOrdersAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, int take, CancellationToken ct = default)
    {
        var top = await PeriodInvoices(scope, branchId, fromUtc, toUtc)
            .GroupBy(i => i.WorkOrderId!.Value)
            .Select(g => new { WorkOrderId = g.Key, Amount = g.Sum(i => i.Amount) })
            .OrderByDescending(x => x.Amount)
            .Take(take)
            .ToListAsync(ct);
        if (top.Count == 0)
            return new List<WorkOrderSpend>();

        var ids = top.Select(t => t.WorkOrderId).ToList();
        var info = await _context.WorkOrders
            .Where(w => ids.Contains(w.Id))
            .Select(w => new
            {
                w.Id, w.TicketId, w.Title, w.Ticket.BranchId,
                BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name,
                AssetName = w.Asset == null ? null : w.Asset.Name
            })
            .ToDictionaryAsync(w => w.Id, ct);
        return top
            .Where(t => info.ContainsKey(t.WorkOrderId))
            .Select(t => new WorkOrderSpend
            {
                WorkOrderId = t.WorkOrderId,
                TicketId = info[t.WorkOrderId].TicketId,
                Title = info[t.WorkOrderId].Title,
                BranchId = info[t.WorkOrderId].BranchId,
                BranchName = info[t.WorkOrderId].BranchName,
                AssetName = info[t.WorkOrderId].AssetName,
                Amount = t.Amount
            })
            .ToList();
    }

    public async Task<List<SupplierPerformance>> SupplierPerformanceAsync(IQueryable<WorkOrder> scope, int? branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var done = scope.Where(w => w.ExecutorSupplierId != null && w.ExecutionCompletedAt != null
            && w.ExecutionCompletedAt >= fromUtc && w.ExecutionCompletedAt < toUtc);
        if (branchId.HasValue)
            done = done.Where(w => w.Ticket.BranchId == branchId.Value);
        var completed = await done
            .GroupBy(w => w.ExecutorSupplierId!.Value)
            .Select(g => new { SupplierId = g.Key, Count = g.Count(), OnTime = g.Count(w => w.ExecutionCompletedAt <= w.SlaDueAt) })
            .ToDictionaryAsync(x => x.SupplierId, ct);
        var spend = await PeriodInvoices(scope, branchId, fromUtc, toUtc)
            .Where(i => i.SupplierId != null)
            .GroupBy(i => i.SupplierId!.Value)
            .Select(g => new { SupplierId = g.Key, Amount = g.Sum(i => i.Amount) })
            .ToDictionaryAsync(x => x.SupplierId, x => x.Amount, ct);

        var ids = completed.Keys.Union(spend.Keys).ToList();
        if (ids.Count == 0)
            return new List<SupplierPerformance>();
        var names = await _context.Suppliers.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return ids
            .Select(id => new SupplierPerformance
            {
                SupplierId = id,
                Name = names.GetValueOrDefault(id, "—"),
                CompletedWorkOrders = completed.TryGetValue(id, out var c) ? c.Count : 0,
                OnTime = completed.TryGetValue(id, out var c2) ? c2.OnTime : 0,
                Spend = spend.GetValueOrDefault(id)
            })
            .OrderByDescending(s => s.Spend)
            .ThenByDescending(s => s.CompletedWorkOrders)
            .ToList();
    }

    public async Task<List<AssetMaintenanceMetrics>> RecurringAssetsAsync(IQueryable<WorkOrder> scope, int? branchId = null, CancellationToken ct = default) =>
        (await AssetMetricsAsync(scope, branchId, ct))
            .Where(a => a.IsRecurring)
            .OrderByDescending(a => a.WorkOrdersLast90Days)
            .ToList();
}
