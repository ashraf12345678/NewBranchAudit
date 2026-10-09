using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Visits (VisitsController) — an admin schedules a Supervisor to visit a branch
// using a given AuditTemplate ("survey"), with an optional recurrence (weekly/monthly); the
// Supervisor sees their own upcoming visits both on the full Calendar here and, in preview form,
// on Dashboard/SupervisorHome. Renamed from ScheduledVisits 2026-09-19, once the audit-
// submission flow (formerly also "Visits", now AuditsController/AuditsViewModels.cs) was renamed
// out of the way — see VisitsController's own doc comment for the full reasoning.
// SupervisorBranch is no longer consulted anywhere in this feature — any supervisor can be
// scheduled to any active branch. ----

/// <summary>
/// 2026-10-01: Visits/Index filters — all GET query-string values, so the URL is shareable and
/// survives a refresh. Bound without a prefix (?q=&amp;supervisorId=&amp;branchId=&amp;templateId=&amp;period=&amp;status=&amp;view=&amp;month=&amp;page=).
/// The rules that turn these into a query live in Services/VisitListQuery.
/// </summary>
public class VisitListFilter
{
    public const string PeriodDefault = "30";
    public static readonly string[] Periods = { "7", "30", "90", "all" };

    public string? Q { get; set; }
    public string? SupervisorId { get; set; }
    public int? BranchId { get; set; }
    public int? TemplateId { get; set; }

    /// <summary>"7"/"30"/"90" = the last N days + everything upcoming; "all" = no date limit.
    /// List view only — the calendar shows its month instead.</summary>
    public string? Period { get; set; }

    /// <summary>Status tab; null = "الكل".</summary>
    public VisitStatus? Status { get; set; }

    /// <summary>"calendar" or anything else (= list).</summary>
    public string? View { get; set; }

    /// <summary>Calendar month, "yyyy-MM".</summary>
    public string? Month { get; set; }

    public int Page { get; set; } = 1;

    public bool IsCalendar => string.Equals(View, "calendar", StringComparison.OrdinalIgnoreCase);
    public string EffectivePeriod => Periods.Contains(Period) ? Period! : PeriodDefault;

    /// <summary>True when any filter other than view/month/page/status differs from the default.</summary>
    public bool HasFilters => !string.IsNullOrWhiteSpace(Q) || !string.IsNullOrEmpty(SupervisorId)
        || BranchId.HasValue || TemplateId.HasValue || EffectivePeriod != PeriodDefault;

    /// <summary>The current filters as route values (for asp-all-route-data), with optional
    /// overrides; null/empty values and defaults are left out to keep URLs short.</summary>
    public Dictionary<string, string> RouteValues(
        VisitStatus? status = null, bool keepStatus = true, string? view = null, string? month = null, int? page = null, string? period = null)
    {
        var d = new Dictionary<string, string>();
        void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) d[key] = value; }

        Add("q", Q?.Trim());
        Add("supervisorId", SupervisorId);
        Add("branchId", BranchId?.ToString());
        Add("templateId", TemplateId?.ToString());
        var p = period ?? EffectivePeriod;
        if (p != PeriodDefault) Add("period", p);
        Add("status", (keepStatus ? status ?? Status : status)?.ToString());
        var v = view ?? (IsCalendar ? "calendar" : null);
        if (v == "calendar") Add("view", v);
        Add("month", v == "calendar" ? month ?? Month : null);
        if ((page ?? 1) > 1) Add("page", page!.Value.ToString());
        return d;
    }
}

/// <summary>2026-10-01: one visit on the admin Visits page (list rows, calendar chips, side panel, CSV).</summary>
public class VisitListRow
{
    public int Id { get; set; }
    public DateOnly ScheduledDate { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorId { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;

    /// <summary>RecurrenceType enum name ("None"/"Weekly"/"Monthly").</summary>
    public string RecurrenceType { get; set; } = string.Empty;
    public bool IsRecurring => RecurrenceType != "None";
    public VisitStatus Status { get; set; }
    public int? AuditId { get; set; }

    /// <summary>Audit.TotalScore — only for completed visits.</summary>
    public decimal? Score { get; set; }

    /// <summary>2026-10-02: AuditTemplate.IncludeInScoring — false shows a «غير محتسب» badge
    /// (branch profile page).</summary>
    public bool TemplateIncludedInScoring { get; set; } = true;

    /// <summary>2026-10-02: tickets generated from this visit's audit (branch profile page only;
    /// filled by DashboardController.Branch for the rows on the current page).</summary>
    public int GeneratedTicketsCount { get; set; }

    /// <summary>Recurring, not-completed rows only: how many visits "this and all following" would
    /// cancel (this one included) — the N in the delete modal.</summary>
    public int FollowingCount { get; set; }

    // ---- 2026-10-09: «زيارة مجمّعة» entry (one row per group; Id = its lead part) ----
    /// <summary>Set when this row stands for a whole group — links to VisitGroups/Details; TemplateName /
    /// SupervisorName then list every part, Score = VisitGroup.CombinedScore, Status = the group's
    /// (Missed = «ناقصة»).</summary>
    public int? VisitGroupId { get; set; }
    public bool IsGroup => VisitGroupId.HasValue;
    public int GroupPartsTotal { get; set; }
    public int GroupPartsCompleted { get; set; }
    public bool GroupIsPartial { get; set; }
}

/// <summary>Posted values of the "زيارة جديدة" modal, re-rendered when VisitsController.Create fails.</summary>
public class VisitCreateInput
{
    public string? SupervisorId { get; set; }
    public int? BranchId { get; set; }
    public int? TemplateId { get; set; }
    public DateOnly? ScheduledDate { get; set; }
    public string RecurrenceType { get; set; } = "None";

    /// <summary>2026-10-09: «زيارة مجمّعة؟ نعم» — Rows replaces SupervisorId/TemplateId.</summary>
    public bool IsGroup { get; set; }
    public List<VisitGroupRowInput> Rows { get; set; } = new();
}

/// <summary>2026-10-09: one posted row «القالب ← المفتش» of the «زيارة مجمّعة» form (rows[i].TemplateId / rows[i].SupervisorId).</summary>
public class VisitGroupRowInput
{
    public int? TemplateId { get; set; }
    public string? SupervisorId { get; set; }
}

/// <summary>2026-10-01: Visits/Index — list or calendar of individual visits (replaced the
/// one-row-per-supervisor table), plus the "زيارة جديدة" modal's option lists.</summary>
public class VisitsIndexViewModel
{
    public VisitListFilter Filter { get; set; } = new();
    public DateOnly Today { get; set; }

    // KPI cards — respect search/supervisor/branch/template, NOT the period or status tab
    // (each card has its own fixed window). See VisitListQuery.LoadKpisAsync.
    public int KpiToday { get; set; }
    public int KpiTodayTotal { get; set; }
    public int KpiCompletedThisMonth { get; set; }
    public int KpiUpcoming7 { get; set; }
    public int KpiMissed { get; set; }

    /// <summary>Tab counts — respect every filter including the period (list) / month (calendar).</summary>
    public Dictionary<VisitStatus, int> StatusCounts { get; set; } = new();
    public int AllCount => StatusCounts.Values.Sum();

    // List view
    public List<VisitListRow> Rows { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageCount { get; set; } = 1;

    // Calendar view
    public DateOnly Month { get; set; }
    public List<VisitListRow> MonthVisits { get; set; } = new();
    public List<VisitListRow> TodayVisits { get; set; } = new();
    public List<VisitListRow> FollowUpVisits { get; set; } = new();

    // Filter dropdowns (every supervisor/branch/template, active or not — old visits may use them)
    public List<SupervisorOption> FilterSupervisors { get; set; } = new();
    public List<BranchOption> FilterBranches { get; set; } = new();
    public List<TemplateOption> FilterTemplates { get; set; } = new();

    // "زيارة جديدة" modal
    public List<SupervisorOption> SupervisorOptions { get; set; } = new();
    public List<BranchOption> BranchOptions { get; set; } = new();

    /// <summary>Active AuditTemplates ("surveys") offered on the "schedule a new visit" form.</summary>
    public List<TemplateOption> TemplateOptions { get; set; } = new();
    public VisitCreateInput CreateInput { get; set; } = new();
    public bool OpenCreateModal { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}


/// <summary>
/// Admin-facing: edit one existing, not-yet-completed Visit (2026-09-19 — "the supervisor can't
/// make it that day, change the date" / reassign branch/supervisor/template). Only reachable for
/// a Visit whose IsCompleted is still false — VisitsController.Update rejects the edit
/// server-side otherwise, not just hides the link. Editing one occurrence of a recurring series
/// only changes that occurrence; it does not move or regenerate the rest of the series.
/// </summary>
public class VisitEditViewModel
{
    public int VisitId { get; set; }
    public string CurrentSupervisorId { get; set; } = string.Empty;
    public int CurrentBranchId { get; set; }
    public int CurrentTemplateId { get; set; }
    public DateOnly ScheduledDate { get; set; }

    /// <summary>RecurrenceType enum name ("None"/"Weekly"/"Monthly") — shown read-only; not
    /// editable here (see class doc comment).</summary>
    public string RecurrenceType { get; set; } = string.Empty;

    public List<SupervisorOption> SupervisorOptions { get; set; } = new();
    public List<BranchOption> BranchOptions { get; set; } = new();
    public List<TemplateOption> TemplateOptions { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>
/// Supervisor-facing: full details of one of their own Visits (2026-09-19) — reached by clicking
/// a visit on Visits/Calendar or the Dashboard/SupervisorHome preview. Two sections: branch (+
/// its manager, so the supervisor knows who to coordinate with on-site) and the visit itself
/// (template, date, recurrence, and the same same-day-gated "ابدأ التدقيق" action already used
/// on Calendar/SupervisorHome — repeated here since this page can also be reached directly).
/// </summary>
public class SupervisorVisitDetailsViewModel
{
    public int VisitId { get; set; }

    // قسم 1: معلومات الفرع ومديره
    public string BranchName { get; set; } = string.Empty;
    public string? BranchCode { get; set; }
    public string? BranchAddress { get; set; }
    public string? BranchCity { get; set; }
    public string? BranchManagerName { get; set; }
    public string? BranchManagerEmail { get; set; }

    // قسم 2: معلومات الزيارة
    public string TemplateName { get; set; } = string.Empty;
    public DateOnly ScheduledDate { get; set; }

    /// <summary>RecurrenceType enum name ("None"/"Weekly"/"Monthly").</summary>
    public string RecurrenceType { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public int? AuditId { get; set; }

    /// <summary>2026-10-01: cancelled by an admin — the page shows "تم إلغاء هذه الزيارة"
    /// instead of the visit actions (old notification links still land here, never a 404).</summary>
    public bool IsCancelled { get; set; }

    /// <summary>2026-10-09: «زيارة مجمّعة — مع: … — x من y مكتمل» when this visit is a part of a group.</summary>
    public string? GroupLine { get; set; }
}

/// <summary>
/// 2026-10-09: Visits/Info — admin-facing «تفاصيل الزيارة» (ManageVisits), reached from the «تفاصيل
/// الزيارة» button on Visits/Index. Shows the visit number, its data, the report link, the tickets its
/// audit generated and — while «إعادة الزيارة» exists — whether it can be revisited right now and why not.
/// </summary>
public class VisitInfoViewModel
{
    public int VisitId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public DateOnly ScheduledDate { get; set; }

    /// <summary>RecurrenceType enum name ("None"/"Weekly"/"Monthly").</summary>
    public string RecurrenceType { get; set; } = string.Empty;
    public bool IsCancelled { get; set; }

    /// <summary>Null when cancelled (cancelled visits have no status).</summary>
    public VisitStatus? Status { get; set; }
    public int? AuditId { get; set; }
    public decimal? Score { get; set; }
    public DateTime? SubmittedAt { get; set; }

    public List<VisitInfoTicketRow> Tickets { get; set; } = new();

    /// <summary>2026-10-09: set when this visit is a part of a «زيارة مجمّعة» (link to its page).</summary>
    public int? VisitGroupId { get; set; }

    // 2026-10-09 — TEMPORARY «إعادة الزيارة» (AuditRevisitRules; AuditsController.Revisit re-checks all of it).
    /// <summary>The visit can be revisited right now.</summary>
    public bool RevisitAllowed { get; set; }

    /// <summary>The viewer holds RevisitAnyVisit (QualityManager) — shows the button.</summary>
    public bool ViewerCanRevisit { get; set; }

    /// <summary>Why it can't be revisited (null when allowed or the visit isn't completed).</summary>
    public string? RevisitBlockedReason { get; set; }

    /// <summary>The block is the switch being off — the page links to Dashboard/Admin.</summary>
    public bool RevisitSwitchOff { get; set; }
}

public class VisitInfoTicketRow
{
    public int Id { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public string StatusLabel { get; set; } = string.Empty;
    public string SeverityLabel { get; set; } = string.Empty;
    public string? WorkOrderStageLabel { get; set; }

    /// <summary>This ticket stops «إعادة الزيارة» (AuditRevisitRules.BlockingTicketIdsAsync).</summary>
    public bool BlocksRevisit { get; set; }

    /// <summary>What was done on it (status / attachments / invoices / work order) — explains BlocksRevisit.</summary>
    public List<string> BlockReasons { get; set; } = new();
}

public class SupervisorOption
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}

public class BranchOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class TemplateOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

/// <summary>One scheduled visit row — used by both the admin list (folded into
/// VisitsIndexViewModel above as "next visit per supervisor") and the Supervisor-facing
/// Calendar/SupervisorHome preview.</summary>
public class ScheduledVisitRow
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public DateOnly ScheduledDate { get; set; }

    /// <summary>RecurrenceType enum name ("None"/"Weekly"/"Monthly").</summary>
    public string RecurrenceType { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }

    /// <summary>Set once IsCompleted is true — links to the audit report this visit produced.</summary>
    public int? AuditId { get; set; }

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة»: show the button (switch on, completed, no
    /// worked-on ticket). Set by VisitsController.Calendar only.</summary>
    public bool CanRevisit { get; set; }

    // ---- 2026-10-09: part of a «زيارة مجمّعة» (filled by VisitGroupContext.FillAsync) ----
    public int? VisitGroupId { get; set; }

    /// <summary>The group's other inspectors' names, or null when every part is this supervisor's.</summary>
    public string? GroupWith { get; set; }
    public int GroupCompleted { get; set; }
    public int GroupTotal { get; set; }
}

/// <summary>Supervisor-facing: their own scheduled visits, simple list/month view.</summary>
public class SupervisorCalendarViewModel
{
    public List<ScheduledVisitRow> Visits { get; set; } = new();
}
