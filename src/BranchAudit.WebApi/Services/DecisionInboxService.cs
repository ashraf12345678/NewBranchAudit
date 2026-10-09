using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-07: builds «صندوق القرارات» for the current user (Operations Manager home, QualityManager home).
/// Read-only: it only LISTS what the existing actions would accept; approving/rejecting/closing/paying still goes
/// through MaintenanceApprovalsController / TicketsController, which re-check everything (policy, scope, state,
/// the atomic double-action claim). Each tab appears only with its policy:
///   عروض أسعار + فواتير = ApproveMaintenanceSpend (IMaintenanceMetricsService.AwaitingQuotations/AwaitingInvoices),
///   إغلاق = ValidateTickets (ClosureQueue.AwaitingClosure, accessible branches),
///   دفع = ManageMaintenanceFinance — Operations Manager only (IMaintenanceMetricsService.ApprovedUnpaidInvoices).
/// Order inside a tab (<see cref="Sort"/>): waiting more than <see cref="LateHours"/> h first (oldest first), then
/// priority (عاجل → منخفضة), then oldest first. Payments: oldest approval first.
/// </summary>
public interface IDecisionInboxService
{
    Task<DecisionInboxModel> BuildAsync(ClaimsPrincipal user, string pagePath, string? activeTab, CancellationToken ct = default);
}

public class DecisionInboxService : IDecisionInboxService
{
    public const int TabSize = 15;
    public const int LateHours = 24;
    public const int PaymentLateDays = 7;
    public const int SupplierHistoryMonths = 12;

    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IAuthorizationService _authorization;
    private readonly IBranchAccessService _branchAccess;
    private readonly UserManager<ApplicationUser> _userManager;

    public DecisionInboxService(IApplicationDbContext context, IWorkOrderService workOrders, IMaintenanceMetricsService metrics,
        IMaintenanceSettingsService settings, IAuthorizationService authorization, IBranchAccessService branchAccess,
        UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _workOrders = workOrders;
        _metrics = metrics;
        _settings = settings;
        _authorization = authorization;
        _branchAccess = branchAccess;
        _userManager = userManager;
    }

    public async Task<DecisionInboxModel> BuildAsync(ClaimsPrincipal user, string pagePath, string? activeTab, CancellationToken ct = default)
    {
        var model = new DecisionInboxModel
        {
            CanApprove = (await _authorization.AuthorizeAsync(user, Policies.ApproveMaintenanceSpend)).Succeeded,
            CanClose = (await _authorization.AuthorizeAsync(user, Policies.ValidateTickets)).Succeeded,
            CanMarkPaid = (await _authorization.AuthorizeAsync(user, Policies.ManageMaintenanceFinance)).Succeeded,
            PagePath = pagePath,
            Settings = await _settings.GetAsync()
        };
        var scope = await _workOrders.ScopedAsync();

        if (model.CanApprove)
        {
            await LoadQuotationsAsync(model, scope, ct);
            await LoadInvoicesAsync(model, scope, ct);
            var oldest = model.Quotations.Select(q => q.WaitingSince).Concat(model.Invoices.Select(i => i.WaitingSince)).ToList();
            model.OldestApprovalSince = oldest.Count == 0 ? null : oldest.Min();
            model.Quotations = model.Quotations.Take(TabSize).ToList();
            model.Invoices = model.Invoices.Take(TabSize).ToList();
        }
        if (model.CanClose)
            await LoadClosingAsync(model, ct);
        if (model.CanMarkPaid)
            await LoadPaymentsAsync(model, scope, ct);

        var tabs = new List<string>();
        if (model.CanApprove) { tabs.Add(DecisionTabs.Quotations); tabs.Add(DecisionTabs.Invoices); }
        if (model.CanClose) tabs.Add(DecisionTabs.Close);
        if (model.CanMarkPaid) tabs.Add(DecisionTabs.Pay);
        model.ActiveTab = activeTab is not null && tabs.Contains(activeTab) ? activeTab
            // default: the first tab that has something, else the first tab
            : tabs.FirstOrDefault(t => Count(model, t) > 0) ?? tabs.FirstOrDefault() ?? DecisionTabs.Quotations;
        return model;
    }

    public static int Count(DecisionInboxModel m, string tab) => tab switch
    {
        DecisionTabs.Quotations => m.QuotationsTotal,
        DecisionTabs.Invoices => m.InvoicesTotal,
        DecisionTabs.Close => m.ClosingTotal,
        DecisionTabs.Pay => m.PaymentsTotal,
        _ => 0
    };

    /// <summary>Late (> 24 h) first, oldest first; then priority; then oldest first.</summary>
    public static List<T> Sort<T>(IEnumerable<T> items) where T : DecisionItemBase =>
        items.OrderBy(i => i.IsLate ? 0 : 1)
            .ThenBy(i => i.IsLate ? 0 : PriorityRank(i.Priority))
            .ThenBy(i => i.WaitingSince)
            .ToList();

    private static int PriorityRank(WorkOrderPriority p) => p switch
    {
        WorkOrderPriority.Urgent => 0,
        WorkOrderPriority.High => 1,
        WorkOrderPriority.Normal => 2,
        _ => 3
    };

    private async Task LoadQuotationsAsync(DecisionInboxModel model, IQueryable<Domain.Entities.WorkOrder> scope, CancellationToken ct)
    {
        var awaiting = _metrics.AwaitingQuotations(scope);
        var rows = await scope
            .Where(w => awaiting.Any(q => q.WorkOrderId == w.Id))
            .Select(w => new
            {
                w.Id,
                w.TicketId,
                w.Title,
                w.Priority,
                BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name,
                CategoryName = w.Category == null ? null
                    : (UiLanguage.IsEnglish && w.Category.NameEn != null ? w.Category.NameEn : w.Category.Name),
                // the live quotations (rejected / not-selected ones are history, not options)
                Quotes = w.Quotations
                    .Where(q => q.Status == QuotationStatus.Nominated || q.Status == QuotationStatus.Collected)
                    .Select(q => new
                    {
                        q.Id, q.SupplierId, SupplierName = q.Supplier.Name, q.Supplier.Kind, q.PreTaxAmount, q.VatAmount, q.Total,
                        q.WarrantyText, q.FileUrl, q.Status, q.NominatedAt, q.CreatedAt
                    })
                    .ToList()
            })
            .ToListAsync(ct);
        model.QuotationsTotal = rows.Count;
        if (rows.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var performance = (await _metrics.SupplierPerformanceAsync(scope, null, now.AddMonths(-SupplierHistoryMonths), now, ct))
            .ToDictionary(p => p.SupplierId);

        model.Quotations = Sort(rows.Select(w =>
        {
            var nominated = w.Quotes.First(q => q.Status == QuotationStatus.Nominated);
            var cheapest = w.Quotes.Min(q => q.Total);
            return new DecisionQuotationGroup
            {
                WorkOrderId = w.Id,
                TicketId = w.TicketId,
                Title = w.Title,
                BranchName = w.BranchName,
                CategoryName = w.CategoryName,
                Priority = w.Priority,
                WaitingSince = nominated.NominatedAt ?? nominated.CreatedAt,
                NominatedQuotationId = nominated.Id,
                NominatedSupplierName = nominated.SupplierName,
                Quotes = w.Quotes
                    .OrderBy(q => q.Status == QuotationStatus.Nominated ? 0 : 1).ThenBy(q => q.Total)
                    .Select(q =>
                    {
                        performance.TryGetValue(q.SupplierId, out var perf);
                        return new DecisionQuote
                        {
                            Id = q.Id,
                            SupplierName = q.SupplierName,
                            SupplierKind = q.Kind,
                            PreTaxAmount = q.PreTaxAmount,
                            VatAmount = q.VatAmount,
                            Total = q.Total,
                            WarrantyText = q.WarrantyText,
                            FileUrl = q.FileUrl,
                            IsNominated = q.Status == QuotationStatus.Nominated,
                            IsCheapest = w.Quotes.Count > 1 && q.Total == cheapest,
                            SlaPercent = perf?.SlaPercent,
                            PastJobs = perf?.CompletedWorkOrders ?? 0
                        };
                    })
                    .ToList()
            };
        }));
    }

    private async Task LoadInvoicesAsync(DecisionInboxModel model, IQueryable<Domain.Entities.WorkOrder> scope, CancellationToken ct)
    {
        var rows = await _metrics.AwaitingInvoices(scope)
            .Select(i => new DecisionInvoiceItem
            {
                InvoiceId = i.Id,
                WorkOrderId = i.WorkOrderId!.Value,
                TicketId = i.TicketId,
                Title = i.WorkOrder!.Title,
                BranchName = UiLanguage.IsEnglish && i.Ticket.Branch.NameEn != null ? i.Ticket.Branch.NameEn : i.Ticket.Branch.Name,
                SupplierName = i.Supplier != null ? i.Supplier.Name : null,
                InvoiceNumber = i.InvoiceNumber,
                QuotationTotal = i.Quotation != null ? i.Quotation.Total : null,
                Amount = i.Amount,
                VariancePercent = i.VariancePercent,
                VarianceReason = i.VarianceReason,
                FileUrl = i.ImageUrl,
                IsResubmission = i.UpdatedAt != null,
                WaitingSince = i.UpdatedAt ?? i.CreatedAt,
                Priority = i.WorkOrder.Priority,
                PhotoCount = i.Ticket.Attachments.Count()
            })
            .ToListAsync(ct);
        model.InvoicesTotal = rows.Count;
        model.Invoices = Sort(rows);
    }

    private async Task LoadClosingAsync(DecisionInboxModel model, CancellationToken ct)
    {
        var query = ClosureQueue.AwaitingClosure(_context);
        var accessible = await _branchAccess.GetAccessibleBranchIdsAsync();
        if (accessible is not null)
            query = query.Where(t => accessible.Contains(t.BranchId));

        var rows = await query
            .Select(t => new
            {
                t.Id,
                t.Severity,
                t.Description,
                t.CreatedAt,
                t.ResolutionNotes,
                TypeName = UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name,
                BranchName = UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name,
                ResolvedAt = t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved).Max(l => (DateTime?)l.ChangedAt),
                ResolvedById = t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved)
                    .OrderByDescending(l => l.ChangedAt).Select(l => l.ChangedById).FirstOrDefault(),
                Photos = t.Attachments.Where(a => a.Purpose == AttachmentPurpose.Resolution).OrderBy(a => a.Id).Select(a => a.FileUrl).Take(4).ToList(),
                PhotoCount = t.Attachments.Count(a => a.Purpose == AttachmentPurpose.Resolution)
            })
            .ToListAsync(ct);
        model.ClosingTotal = rows.Count;
        if (rows.Count == 0)
            return;

        // the stage-8 work orders of those tickets (one per ticket), loaded separately with their invoice statuses
        var ticketIds = rows.Select(r => r.Id).ToList();
        var workOrders = (await _context.WorkOrders
                .Where(w => ticketIds.Contains(w.TicketId))
                .Select(w => new { w.Id, w.TicketId, w.Title, w.Priority, w.NoCost, w.BranchConfirmedAt, w.BranchConfirmedById })
                .ToListAsync(ct))
            .ToDictionary(w => w.TicketId);
        var workOrderIds = workOrders.Values.Select(w => w.Id).ToList();
        var invoiceStatuses = (await _context.Invoices
                .Where(i => i.WorkOrderId != null && workOrderIds.Contains(i.WorkOrderId.Value))
                .Select(i => new { WorkOrderId = i.WorkOrderId!.Value, i.Status })
                .ToListAsync(ct))
            .GroupBy(i => i.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.Select(i => i.Status).ToList());
        model.ClosingMaintenanceTotal = workOrders.Count;

        var userIds = rows.Select(r => r.ResolvedById).Concat(workOrders.Values.Select(w => w.BranchConfirmedById))
            .Where(id => id != null).Select(id => id!).Distinct().ToList();
        var names = await _userManager.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        string? NameOf(string? id) => id is not null && names.TryGetValue(id, out var n) ? n : null;

        model.Closing = Sort(rows.Select(r =>
        {
            var w = workOrders.GetValueOrDefault(r.Id);
            return new DecisionClosingItem
            {
                TicketId = r.Id,
                WorkOrderId = w?.Id,
                Title = w?.Title ?? (string.IsNullOrWhiteSpace(r.Description) ? r.TypeName : r.Description!),
                BranchName = r.BranchName,
                Priority = w?.Priority ?? WorkOrderService.PriorityFromSeverity(r.Severity),
                WaitingSince = w?.BranchConfirmedAt ?? r.ResolvedAt ?? r.CreatedAt,
                Photos = r.Photos,
                PhotoCount = r.PhotoCount,
                ConfirmedByName = NameOf(w?.BranchConfirmedById),
                ConfirmedAt = w?.BranchConfirmedAt,
                ResolvedByName = NameOf(r.ResolvedById),
                ResolutionNotes = r.ResolutionNotes,
                CanCloseNow = w is null || WorkOrderService.InvoicesAllowClosing(w.NoCost,
                    invoiceStatuses.GetValueOrDefault(w.Id) ?? new List<InvoiceStatus>())
            };
        })).Take(TabSize).ToList();
    }

    private async Task LoadPaymentsAsync(DecisionInboxModel model, IQueryable<Domain.Entities.WorkOrder> scope, CancellationToken ct)
    {
        var unpaid = _metrics.ApprovedUnpaidInvoices(scope);
        (model.PaymentsTotal, model.PaymentsAmount) = await _metrics.ApprovedUnpaidAsync(scope, ct);
        var rows = await unpaid
            .OrderBy(i => i.ApprovedAt ?? i.UpdatedAt ?? i.CreatedAt).ThenBy(i => i.Id)
            .Take(TabSize)
            .Select(i => new DecisionPaymentItem
            {
                InvoiceId = i.Id,
                WorkOrderId = i.WorkOrderId!.Value,
                TicketId = i.TicketId,
                BranchName = UiLanguage.IsEnglish && i.Ticket.Branch.NameEn != null ? i.Ticket.Branch.NameEn : i.Ticket.Branch.Name,
                SupplierName = i.Supplier != null ? i.Supplier.Name : null,
                InvoiceNumber = i.InvoiceNumber,
                Amount = i.Amount,
                WaitingSince = i.ApprovedAt ?? i.UpdatedAt ?? i.CreatedAt,
                Priority = i.WorkOrder!.Priority
            })
            .ToListAsync(ct);
        var decisions = await _workOrders.GetDecisionsAsync(MaintenanceApprovalEntity.Invoice, rows.Select(r => r.InvoiceId).ToList());
        foreach (var r in rows)
            r.ApprovedBy = decisions.TryGetValue(r.InvoiceId, out var d) && d.Action == MaintenanceApprovalAction.Approved ? d : null;
        model.Payments = rows;
    }
}
