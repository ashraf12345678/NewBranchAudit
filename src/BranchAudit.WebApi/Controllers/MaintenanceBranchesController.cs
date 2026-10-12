using System.Globalization;
using System.Text;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 3 — «الفروع والأصول» (design C, without the home hero/KPI row).
/// Policies.ViewMaintenance (MaintenanceManager, OperationsManager, QualityManager, CEO — QM/CEO read-only:
/// adding/editing assets stays on AssetsController = ManageWorkOrders). Every number comes from
/// IMaintenanceMetricsService (shared with the phase-4 home and phase-5 reports) over the caller's scoped work
/// orders. No migration.
/// </summary>
[Authorize(Policy = Policies.ViewMaintenance)]
public class MaintenanceBranchesController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IBranchAccessService _branchAccess;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _userManager;

    public MaintenanceBranchesController(IApplicationDbContext context, IWorkOrderService workOrders,
        IMaintenanceMetricsService metrics, IMaintenanceSettingsService settings, IBranchAccessService branchAccess,
        IAuthorizationService authorization, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _workOrders = workOrders;
        _metrics = metrics;
        _settings = settings;
        _branchAccess = branchAccess;
        _authorization = authorization;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, string? tab)
    {
        var scope = await _workOrders.ScopedAsync();
        var vm = new MaintenanceBranchesViewModel
        {
            Branches = await _metrics.BranchSummariesAsync(scope),
            Tab = tab is "history" or "invoices" ? tab : "assets",
            Settings = await _settings.GetAsync(),
            CanManage = (await _authorization.AuthorizeAsync(User, Policies.ManageWorkOrders)).Succeeded
        };

        // Selected branch: the requested active branch, else the top of the list (highest spend).
        var selected = branchId.HasValue
            ? vm.Branches.FirstOrDefault(b => b.BranchId == branchId.Value)
            : vm.Branches.FirstOrDefault();
        if (selected is null)
            return View(vm);

        vm.SelectedBranchId = selected.BranchId;
        vm.SelectedBranchName = selected.Name;
        vm.BranchManagerName = (await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome))
            .FirstOrDefault(u => u.IsActive && u.ManagedBranchId == selected.BranchId)?.FullName;
        vm.AssetCount = await _context.Assets.CountAsync(a => a.BranchId == selected.BranchId && a.IsActive);
        vm.Stats = await _metrics.BranchStatsAsync(scope, selected.BranchId);
        vm.CanViewBranchTickets = (await _authorization.AuthorizeAsync(User, Policies.ViewTickets)).Succeeded
            && await _branchAccess.CanAccessBranchAsync(selected.BranchId);

        switch (vm.Tab)
        {
            case "history":
                vm.WorkOrders = await WorkOrderRows(scope.Where(w => w.Ticket.BranchId == selected.BranchId));
                break;
            case "invoices":
                vm.Invoices = await InvoiceRows(scope, selected.BranchId, assetId: null);
                break;
            default:
                vm.Assets = await _metrics.AssetMetricsAsync(scope, selected.BranchId);
                break;
        }

        return View(vm);
    }

    /// <summary>One asset: its metrics, work-order history and invoices.</summary>
    [HttpGet]
    public async Task<IActionResult> Asset(int id)
    {
        var asset = await _context.Assets.Include(a => a.Branch).FirstOrDefaultAsync(a => a.Id == id);
        if (asset is null)
            return NotFound();

        var scope = await _workOrders.ScopedAsync();
        var metrics = (await _metrics.AssetMetricsAsync(scope, asset.BranchId)).FirstOrDefault(m => m.AssetId == id)
            ?? new AssetMaintenanceMetrics
            {
                // Inactive asset: AssetMetricsAsync lists active ones only — show its facts without the counters.
                AssetId = asset.Id, BranchId = asset.BranchId, Code = asset.Code, Name = asset.Name,
                PurchaseYear = asset.PurchaseYear, WarrantyUntil = asset.WarrantyUntil,
                ReplacementCost = asset.ReplacementCost, IsRetired = asset.Status == AssetStatus.Retired
            };

        return View(new MaintenanceAssetDetailsViewModel
        {
            Metrics = metrics,
            BranchName = UiLanguage.Pick(asset.Branch.Name, asset.Branch.NameEn),
            Notes = asset.Notes,
            WorkOrders = await WorkOrderRows(scope.Where(w => w.AssetId == id)),
            Invoices = await InvoiceRows(scope, branchId: null, assetId: id),
            CanManage = (await _authorization.AuthorizeAsync(User, Policies.ManageWorkOrders)).Succeeded,
            Settings = await _settings.GetAsync()
        });
    }

    /// <summary>
    /// «تقرير الفرع» — the branch's work orders (created in the period) and maintenance invoices (dated in the
    /// period) as one CSV, UTF-8 with BOM so Excel opens the Arabic correctly (same as Visits/Export).
    /// period = month (default) | year.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Export(int branchId, string? period)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive);
        if (branch is null)
            return NotFound();

        var isYear = period == "year";
        var fromUtc = isYear ? MaintenanceMetricsService.YearStartUtc : MaintenanceMetricsService.MonthStartUtc;
        var scope = (await _workOrders.ScopedAsync()).Where(w => w.Ticket.BranchId == branchId);
        var settings = await _settings.GetAsync();
        var currency = MaintenanceText.Currency(settings);
        string Num(decimal? d) => d?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
        string When(DateTime? utc) => utc is null ? string.Empty : MaintenanceText.When(utc.Value);

        var workOrders = await scope
            .Where(w => w.CreatedAt >= fromUtc)
            .OrderBy(w => w.CreatedAt)
            .Select(w => new
            {
                w.TicketId, w.Title, w.Priority, w.Stage, w.CreatedAt, w.ExecutionCompletedAt, w.ClosedAt, w.NoCost,
                Category = w.Category == null ? null : w.Category.Name,
                Asset = w.Asset == null ? null : w.Asset.Code + " " + w.Asset.Name,
                Executor = w.ExecutorSupplier == null ? null : w.ExecutorSupplier.Name
            })
            .ToListAsync();
        var invoices = await _context.Invoices
            .Where(i => i.WorkOrderId != null && i.CreatedAt >= fromUtc && scope.Any(w => w.Id == i.WorkOrderId))
            .OrderBy(i => i.CreatedAt)
            .Select(i => new
            {
                i.InvoiceNumber, Supplier = i.Supplier == null ? null : i.Supplier.Name, i.TicketId, i.CreatedAt,
                i.PreTaxAmount, i.VatAmount, i.Amount, i.Status, i.VariancePercent, i.PaidAt
            })
            .ToListAsync();

        var sb = new StringBuilder();
        void Row(params string?[] cells) =>
            sb.Append(string.Join(",", cells.Select(c => "\"" + (c ?? string.Empty).Replace("\"", "\"\"") + "\""))).Append("\r\n");

        Row(UiText.T("تقرير صيانة الفرع"), UiLanguage.Pick(branch.Name, branch.NameEn),
            isYear ? UiText.T("من بداية السنة") : UiText.T("هذا الشهر"), AppClock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Row();
        Row(UiText.T("أوامر العمل"));
        Row(UiText.T("رقم التذكرة"), UiText.T("العنوان"), UiText.T("التصنيف"), UiText.T("الأصل"), UiText.T("الأولوية"),
            UiText.T("المرحلة"), UiText.T("المنفّذ"), UiText.T("تاريخ الإنشاء"), UiText.T("إنهاء التنفيذ"), UiText.T("الإغلاق"), UiText.T("بدون تكلفة"));
        foreach (var w in workOrders)
            Row(w.TicketId.ToString(CultureInfo.InvariantCulture), w.Title, w.Category, w.Asset, MaintenanceText.PriorityLabel(w.Priority),
                MaintenanceText.StageChip(w.Stage), w.Executor, When(w.CreatedAt), When(w.ExecutionCompletedAt), When(w.ClosedAt),
                w.NoCost ? UiText.T("نعم") : string.Empty);
        Row();
        Row(UiText.T("الفواتير"), currency);
        Row(UiText.T("رقم الفاتورة"), UiText.T("المورد"), UiText.T("رقم التذكرة"), UiText.T("التاريخ"), UiText.T("قبل الضريبة"),
            UiText.T("الضريبة"), UiText.T("الإجمالي"), UiText.T("الحالة"), UiText.T("الفرق عن العرض %"), UiText.T("تاريخ الدفع"));
        foreach (var i in invoices)
            Row(i.InvoiceNumber, i.Supplier, i.TicketId.ToString(CultureInfo.InvariantCulture), When(i.CreatedAt), Num(i.PreTaxAmount),
                Num(i.VatAmount), Num(i.Amount), MaintenanceText.InvoiceStatusLabel(i.Status), Num(i.VariancePercent), When(i.PaidAt));

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        var fileName = UiText.T("تقرير صيانة - {0} - {1}.csv", UiLanguage.Pick(branch.Name, branch.NameEn),
            AppClock.Today.ToString(isYear ? "yyyy" : "yyyy-MM", CultureInfo.InvariantCulture));
        return File(bytes, "text/csv; charset=utf-8", string.Concat(fileName.Split(Path.GetInvalidFileNameChars())));
    }

    // ===================== Helpers =====================

    private static async Task<List<WorkOrderRow>> WorkOrderRows(IQueryable<WorkOrder> query) =>
        await query
            .OrderByDescending(w => w.CreatedAt)
            .Select(w => new WorkOrderRow
            {
                Id = w.Id,
                TicketId = w.TicketId,
                Title = w.Title,
                BranchId = w.Ticket.BranchId,
                BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name,
                CategoryName = w.Category == null ? null : (UiLanguage.IsEnglish && w.Category.NameEn != null ? w.Category.NameEn : w.Category.Name),
                AssetLabel = w.Asset == null ? null : w.Asset.Code + " · " + w.Asset.Name,
                ExecutorName = w.ExecutorSupplier == null ? null : w.ExecutorSupplier.Name,
                Priority = w.Priority,
                Stage = w.Stage,
                IsWaitingForParts = w.IsWaitingForParts,
                SlaDueAt = w.SlaDueAt,
                CreatedAt = w.CreatedAt
            })
            .ToListAsync();

    private async Task<List<MaintenanceInvoiceRow>> InvoiceRows(IQueryable<WorkOrder> scope, int? branchId, int? assetId)
    {
        var q = _context.Invoices.Where(i => i.WorkOrderId != null && scope.Any(w => w.Id == i.WorkOrderId));
        if (branchId.HasValue)
            q = q.Where(i => i.Ticket.BranchId == branchId.Value);
        if (assetId.HasValue)
            q = q.Where(i => i.WorkOrder!.AssetId == assetId.Value);

        return await q
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new MaintenanceInvoiceRow
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                SupplierName = i.Supplier != null ? i.Supplier.Name : null,
                TicketId = i.TicketId,
                WorkOrderId = i.WorkOrderId,
                CreatedAt = i.CreatedAt,
                Total = i.Amount,
                Status = i.Status,
                VariancePercent = i.VariancePercent,
                FileUrl = i.ImageUrl
            })
            .ToListAsync();
    }
}
