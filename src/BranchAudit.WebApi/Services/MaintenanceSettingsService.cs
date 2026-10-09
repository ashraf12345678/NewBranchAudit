using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-06 (maintenance phase 1): the single MaintenanceSettings row (SLA hours, VAT rate, currency).
/// Read once per request. If the row is missing (migration's seed not applied), the entity's own
/// defaults are returned — never saved from here.
/// </summary>
public interface IMaintenanceSettingsService
{
    Task<MaintenanceSettings> GetAsync(CancellationToken cancellationToken = default);
}

public class MaintenanceSettingsService : IMaintenanceSettingsService
{
    private readonly IApplicationDbContext _context;
    private MaintenanceSettings? _cached;

    public MaintenanceSettingsService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<MaintenanceSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        _cached ??= await _context.MaintenanceSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(cancellationToken)
                    ?? new MaintenanceSettings();
        return _cached;
    }
}

/// <summary>
/// 2026-10-06: labels and formatting for the maintenance screens — one place, so views never
/// hard-code a currency, a stage name or an SLA wording.
/// </summary>
public static class MaintenanceText
{
    /// <summary>Currency as shown in the current UI language: «ر.س» in Arabic, "SAR" in English.</summary>
    public static string Currency(MaintenanceSettings s) => UiLanguage.IsEnglish ? s.CurrencyCodeEn : s.CurrencySymbolAr;

    /// <summary>«3,200 ر.س» / "SAR 3,200" — digits always Latin, decimals only when there are any.</summary>
    public static string Money(decimal amount, MaintenanceSettings s)
    {
        var number = amount.ToString("#,0.##", CultureInfo.InvariantCulture);
        return UiLanguage.IsEnglish ? $"{s.CurrencyCodeEn} {number}" : $"{number} {s.CurrencySymbolAr}";
    }

    public static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static readonly WorkOrderStage[] TimelineStages =
    {
        WorkOrderStage.TicketReceived, WorkOrderStage.Assessment, WorkOrderStage.Quotation, WorkOrderStage.QuoteApproval,
        WorkOrderStage.Execution, WorkOrderStage.Completion, WorkOrderStage.BranchConfirmation, WorkOrderStage.Closure
    };

    /// <summary>Stages at which the SLA clock has stopped (the work is done). Phase 1 never reaches them.</summary>
    public static readonly WorkOrderStage[] SlaStoppedStages =
    {
        WorkOrderStage.Completion, WorkOrderStage.BranchConfirmation, WorkOrderStage.Closure, WorkOrderStage.Closed
    };

    public static string StageLabel(WorkOrderStage stage) => stage switch
    {
        WorkOrderStage.TicketReceived => UiText.T("تذكرة من الفرع"),
        WorkOrderStage.Assessment => UiText.T("تقييم الصيانة"),
        WorkOrderStage.Quotation => UiText.T("عرض السعر"),
        WorkOrderStage.QuoteApproval => UiText.T("اعتماد السعر"),
        WorkOrderStage.Execution => UiText.T("التنفيذ"),
        WorkOrderStage.Completion => UiText.T("صور «بعد» + الفاتورة"),
        WorkOrderStage.BranchConfirmation => UiText.T("تأكيد مدير الفرع"),
        WorkOrderStage.Closure => UiText.T("إغلاق"),
        _ => UiText.T("مغلق")
    };

    /// <summary>Short status chip for lists/headers («جديد»، «قيد التقييم»…).</summary>
    public static string StageChip(WorkOrderStage stage) => stage switch
    {
        WorkOrderStage.TicketReceived => UiText.T("جديد"),
        WorkOrderStage.Assessment => UiText.T("قيد التقييم"),
        WorkOrderStage.Quotation => UiText.T("جمع عروض الأسعار"),
        WorkOrderStage.QuoteApproval => UiText.T("بانتظار اعتماد السعر"),
        WorkOrderStage.Execution => UiText.T("قيد التنفيذ"),
        WorkOrderStage.Completion => UiText.T("بانتظار الإرسال للفرع"),
        WorkOrderStage.BranchConfirmation => UiText.T("بانتظار تأكيد الفرع"),
        WorkOrderStage.Closure => UiText.T("بانتظار الإغلاق"),
        _ => UiText.T("مغلق")
    };

    /// <summary>CSS custom property for the stage chip (site.css --rgb-* tokens).</summary>
    public static string StageTone(WorkOrderStage stage) => stage switch
    {
        WorkOrderStage.TicketReceived => "--rgb-text-muted",
        WorkOrderStage.Assessment => "--rgb-info",
        WorkOrderStage.Quotation => "--rgb-info",
        WorkOrderStage.QuoteApproval => "--rgb-warning",
        WorkOrderStage.Execution => "--rgb-warning",
        WorkOrderStage.Closed => "--rgb-text-muted",
        _ => "--rgb-accent"
    };

    public static string PriorityLabel(WorkOrderPriority p) => p switch
    {
        WorkOrderPriority.Urgent => UiText.T("عاجلة"),
        WorkOrderPriority.High => UiText.T("عالية"),
        WorkOrderPriority.Low => UiText.T("منخفضة"),
        _ => UiText.T("عادية")
    };

    public static string PriorityTone(WorkOrderPriority p) => p switch
    {
        WorkOrderPriority.Urgent => "--rgb-danger",
        WorkOrderPriority.High => "--rgb-warning",
        WorkOrderPriority.Low => "--rgb-text-faint",
        _ => "--rgb-info"
    };

    public static readonly WorkOrderPriority[] PrioritiesBySeverity =
        { WorkOrderPriority.Urgent, WorkOrderPriority.High, WorkOrderPriority.Normal, WorkOrderPriority.Low };

    public static string AssetStatusLabel(AssetStatus s) => s switch
    {
        AssetStatus.NeedsFollowUp => UiText.T("يحتاج متابعة"),
        AssetStatus.Critical => UiText.T("حرج"),
        AssetStatus.Retired => UiText.T("خارج الخدمة"),
        _ => UiText.T("سليم")
    };

    public static string AssetStatusTone(AssetStatus s) => s switch
    {
        AssetStatus.NeedsFollowUp => "--rgb-warning",
        AssetStatus.Critical => "--rgb-danger",
        AssetStatus.Retired => "--rgb-text-faint",
        _ => "--rgb-accent"
    };

    public static string SupplierKindLabel(SupplierKind k) =>
        k == SupplierKind.Internal ? UiText.T("فني داخلي") : UiText.T("مورد خارجي");

    public static string QuotationStatusLabel(QuotationStatus s) => s switch
    {
        QuotationStatus.Nominated => UiText.T("مرشح — بانتظار الاعتماد"),
        QuotationStatus.Approved => UiText.T("معتمد"),
        QuotationStatus.Rejected => UiText.T("مرفوض"),
        QuotationStatus.NotSelected => UiText.T("لم يُختر"),
        _ => UiText.T("مُجمّع")
    };

    /// <summary>2026-10-06 (phase 2): invoice status chip text.</summary>
    public static string InvoiceStatusLabel(InvoiceStatus s) => s switch
    {
        InvoiceStatus.PendingApproval => UiText.T("بانتظار الاعتماد"),
        InvoiceStatus.Rejected => UiText.T("مرفوضة"),
        InvoiceStatus.Paid => UiText.T("مدفوعة"),
        _ => UiText.T("معتمدة")
    };

    public static string InvoiceStatusTone(InvoiceStatus s) => s switch
    {
        InvoiceStatus.PendingApproval => "--rgb-warning",
        InvoiceStatus.Rejected => "--rgb-danger",
        InvoiceStatus.Paid => "--rgb-accent",
        _ => "--rgb-info"
    };

    /// <summary>«+12%» / «-3%» for a variance badge.</summary>
    public static string VarianceText(decimal percent) =>
        (percent > 0 ? "+" : string.Empty) + percent.ToString("0.#", CultureInfo.InvariantCulture) + "%";

    public static string ApprovalActionLabel(MaintenanceApprovalAction a) => a switch
    {
        MaintenanceApprovalAction.Approved => UiText.T("اعتماد"),
        MaintenanceApprovalAction.Rejected => UiText.T("رفض"),
        MaintenanceApprovalAction.Submitted => UiText.T("إرسال"),
        MaintenanceApprovalAction.Resubmitted => UiText.T("إعادة إرسال"),
        MaintenanceApprovalAction.Paid => UiText.T("دفع"),
        _ => UiText.T("ترشيح")
    };

    /// <summary>Role label for a log row's ActorRole (the UserRole name).</summary>
    public static string RoleLabel(string role) => role switch
    {
        nameof(UserRole.MaintenanceManager) => UiText.T("مدير الصيانة"),
        nameof(UserRole.OperationsManager) => UiText.T("مدير التشغيل"),
        nameof(UserRole.QualityManager) => UiText.T("مدير جودة"),
        nameof(UserRole.BranchManager) => UiText.T("مدير فرع"),
        nameof(UserRole.CEO) => UiText.T("الرئيس التنفيذي"),
        nameof(UserRole.Supervisor) => UiText.T("مشرف"),
        _ => role
    };

    /// <summary>
    /// SLA wording for a due time (UTC): «متبقي 5 ساعة» / «متأخرة 5 ساعة عن الـSLA»; null when the
    /// clock has stopped. Calendar hours, no pause while waiting for parts (decided 2026-10-06).
    /// </summary>
    public static (string Text, bool Overdue)? Sla(DateTime dueUtc, WorkOrderStage stage)
    {
        if (SlaStoppedStages.Contains(stage))
            return null;

        var diff = dueUtc - DateTime.UtcNow;
        var overdue = diff < TimeSpan.Zero;
        var span = overdue ? -diff : diff;
        var duration = span.TotalHours < 1 ? UiText.T("أقل من ساعة")
            : span.TotalHours < 48 ? UiText.T("{0} ساعة", (int)span.TotalHours)
            : UiText.T("{0} يوم", (int)span.TotalDays);
        return overdue
            ? (UiText.T("متأخرة {0} عن الـSLA", duration), true)
            : (UiText.T("متبقي {0}", duration), false);
    }

    /// <summary>2026-10-07: ticket status wording on work-order pages (the MaintenanceManager has no ticket pages).</summary>
    public static string TicketStatusLabel(TicketStatus status) => status switch
    {
        TicketStatus.Open => UiText.T("مفتوحة"),
        TicketStatus.InProgress => UiText.T("قيد المعالجة"),
        TicketStatus.Resolved => UiText.T("تم الحل"),
        TicketStatus.Reopened => UiText.T("أعيد فتحها"),
        TicketStatus.Closed => UiText.T("مغلقة"),
        _ => UiText.T("مرفوضة")
    };

    /// <summary>2026-10-07: ticket severity wording on work-order pages.</summary>
    public static string SeverityLabel(SeverityLevel severity) => severity switch
    {
        SeverityLevel.High => UiText.T("عالية"),
        SeverityLevel.Medium => UiText.T("متوسطة"),
        _ => UiText.T("منخفضة")
    };

    /// <summary>Business-local date/time for a UTC timestamp («1 أكتوبر 9:40 ص» style is left to the view).</summary>
    public static string When(DateTime utc) =>
        AppClock.ToBusinessTime(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
