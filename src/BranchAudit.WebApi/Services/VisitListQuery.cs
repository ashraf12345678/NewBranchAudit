using BranchAudit.WebApi.Authorization;
using System.Globalization;
using System.Text;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-01: the admin Visits page (Visits/Index list + calendar view + CSV export) — one place for
/// how <see cref="VisitListFilter"/> turns into queries, so VisitsController stays thin and the list,
/// tabs, KPIs, calendar and export can never disagree. Same pattern as SentTasksQuery/BranchRowsQuery.
///
/// Everything starts from <see cref="FilteredAsync"/> (not cancelled + search/supervisor/branch/
/// template); status always comes from VisitQueries (one rule, translated to SQL).
///   • KPIs: filtered only (each card has its own fixed window — the period/tab would make them lie).
///   • Tab counts + list + export: filtered + period (list) or month (calendar).
/// </summary>
public static class VisitListQuery
{
    public const int PageSize = 25;

    public static async Task<VisitsIndexViewModel> BuildIndexAsync(
        IApplicationDbContext context, UserManager<ApplicationUser> userManager, VisitListFilter filter,
        CancellationToken ct = default, ScopeSpec? scope = null)
    {
        var today = AppClock.Today;
        var vm = new VisitsIndexViewModel { Filter = filter, Today = today };
        var filtered = await FilteredAsync(context, userManager, filter, ct, scope);

        await LoadKpisAsync(vm, filtered, today, ct);

        if (filter.IsCalendar)
        {
            vm.Month = ParseMonth(filter.Month, today);
            var inMonth = InMonth(filtered, vm.Month);
            vm.StatusCounts = await CountByStatusAsync(inMonth, today, ct);
            vm.MonthVisits = await ToRowsAsync(
                WithTab(inMonth, filter.Status, today).OrderBy(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate)).ThenBy(v => v.Id),
                context, userManager, today, withFollowingCount: false, ct);
            vm.TodayVisits = await ToRowsAsync(
                filtered.Where(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) == today).OrderBy(v => v.Id),
                context, userManager, today, withFollowingCount: false, ct);
            vm.FollowUpVisits = await ToRowsAsync(
                inMonth.WithEntryStatus(VisitStatus.Missed, today).OrderByDescending(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate)).ThenByDescending(v => v.Id),
                context, userManager, today, withFollowingCount: false, ct);
        }
        else
        {
            var inPeriod = InPeriod(filtered, filter.EffectivePeriod, today);
            vm.StatusCounts = await CountByStatusAsync(inPeriod, today, ct);
            var tab = WithTab(inPeriod, filter.Status, today);
            vm.TotalCount = await tab.CountAsync(ct);
            vm.PageCount = Math.Max(1, (int)Math.Ceiling(vm.TotalCount / (double)PageSize));
            vm.Page = Math.Clamp(filter.Page, 1, vm.PageCount);
            vm.Rows = await ToRowsAsync(
                NewestFirst(tab).Skip((vm.Page - 1) * PageSize).Take(PageSize),
                context, userManager, today, withFollowingCount: true, ct);
        }

        return vm;
    }

    /// <summary>The CSV export: exactly the list view's rows (filters + period + tab), every page.</summary>
    public static async Task<byte[]> BuildCsvAsync(
        IApplicationDbContext context, UserManager<ApplicationUser> userManager, VisitListFilter filter,
        CancellationToken ct = default, ScopeSpec? scope = null)
    {
        var today = AppClock.Today;
        var filtered = await FilteredAsync(context, userManager, filter, ct, scope);
        var rows = await ToRowsAsync(
            NewestFirst(WithTab(InPeriod(filtered, filter.EffectivePeriod, today), filter.Status, today)),
            context, userManager, today, withFollowingCount: false, ct);

        var sb = new StringBuilder();
        void Line(params string[] cells) =>
            sb.Append(string.Join(",", cells.Select(c => "\"" + c.Replace("\"", "\"\"") + "\""))).Append("\r\n");

        Line(UiText.T("التاريخ"), UiText.T("الفرع"), UiText.T("المشرف"), UiText.T("القالب"),
             UiText.T("التكرار"), UiText.T("الحالة"), UiText.T("النتيجة"));
        foreach (var r in rows)
        {
            Line(r.ScheduledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.BranchName, r.SupervisorName,
                 r.TemplateName, RecurrenceLabel(r.RecurrenceType), RowStatusLabel(r),
                 r.Score?.ToString("0.##", CultureInfo.InvariantCulture) ?? "");
        }

        // UTF-8 with BOM, so Excel opens the Arabic text correctly.
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    /// <summary>
    /// The filter dropdowns + "زيارة جديدة" modal option lists (moved here from VisitsController on
    /// 2026-10-02 so the branch profile page fills them the same way). Filters list everything (old
    /// visits may use an inactive branch/template); the "new visit" form only offers active ones.
    /// </summary>
    public static async Task LoadOptionsAsync(
        VisitsIndexViewModel vm, IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        CancellationToken ct = default)
    {
        var supervisors = (await PermissionHolders.UsersAsync(context, userManager, Policies.SubmitVisits, ct))
            .OrderBy(s => s.FullName)
            .Select(s => new SupervisorOption { Id = s.Id, FullName = s.FullName })
            .ToList();
        var branches = await context.Branches
            .OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.IsActive, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
            .ToListAsync(ct);
        var templates = await context.AuditTemplates
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.IsActive, Name = UiLanguage.IsEnglish && t.NameEn != null ? t.NameEn : t.Name })
            .ToListAsync(ct);

        vm.FilterSupervisors = supervisors;
        vm.FilterBranches = branches.Select(b => new BranchOption { Id = b.Id, Name = b.Name }).ToList();
        vm.FilterTemplates = templates.Select(t => new TemplateOption { Id = t.Id, Name = t.Name }).ToList();
        vm.SupervisorOptions = supervisors;
        vm.BranchOptions = branches.Where(b => b.IsActive).Select(b => new BranchOption { Id = b.Id, Name = b.Name }).ToList();
        vm.TemplateOptions = templates.Where(t => t.IsActive).Select(t => new TemplateOption { Id = t.Id, Name = t.Name }).ToList();
    }

    public static string StatusLabel(VisitStatus status) => status switch
    {
        VisitStatus.Completed => UiText.T("تمت"),
        VisitStatus.Today => UiText.T("اليوم"),
        VisitStatus.Upcoming => UiText.T("قادمة"),
        _ => UiText.T("فائتة")
    };

    /// <summary>2026-10-09: a list row's label — a «زيارة مجمّعة» past its date with a part missing is «ناقصة».</summary>
    public static string RowStatusLabel(VisitListRow r) =>
        r.IsGroup && r.Status == VisitStatus.Missed ? UiText.T("ناقصة") : StatusLabel(r.Status);

    /// <summary>2026-10-09: «مجمّعة · 2/3» (submitted parts / all parts).</summary>
    public static string GroupProgressLabel(VisitListRow r) =>
        UiText.T("مجمّعة · {0}/{1}", r.GroupPartsCompleted, r.GroupPartsTotal);

    /// <summary>site.css .visit-* class for a status badge / calendar chip.</summary>
    public static string StatusCss(VisitStatus status) => status switch
    {
        VisitStatus.Completed => "visit-completed",
        VisitStatus.Today => "visit-today",
        VisitStatus.Upcoming => "visit-upcoming",
        _ => "visit-missed"
    };

    public static string RecurrenceLabel(string recurrenceType) => recurrenceType switch
    {
        "Weekly" => UiText.T("أسبوعي"),
        "Monthly" => UiText.T("شهري"),
        _ => UiText.T("مرة واحدة")
    };

    /// <summary>"yyyy-MM" → first day of that month; anything else → the current month.</summary>
    public static DateOnly ParseMonth(string? month, DateOnly today) =>
        DateOnly.TryParseExact((month ?? "") + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : new DateOnly(today.Year, today.Month, 1);

    // ---- building blocks ----

    private static async Task<IQueryable<Visit>> FilteredAsync(
        IApplicationDbContext context, UserManager<ApplicationUser> userManager, VisitListFilter f, CancellationToken ct, ScopeSpec? scope = null)
    {
        // 2026-10-09: one entry per «زيارة مجمّعة» (its lead part); the supervisor/template filters and the
        // search match a group when ANY of its parts matches.
        var q = context.Visits.AsNoTracking().NotCancelled().OneEntryPerGroup();

        // 2026-10-10 (positions plan, phase 4): the caller's ManageVisits scope (null = no limit, e.g. the branch
        // profile, which is already branch-checked) — the «فروعه» branches or the people it covers (any part of a group).
        if (scope is { IsAll: false })
        {
            var scopeBranches = scope.BranchIds;
            var scopeUsers = scope.UserIds;
            q = q.Where(v => scopeBranches.Contains(v.BranchId) || scopeUsers.Contains(v.SupervisorId)
                             || (v.VisitGroupId != null && v.VisitGroup!.Parts.Any(p => scopeUsers.Contains(p.SupervisorId))));
        }

        if (!string.IsNullOrEmpty(f.SupervisorId))
            q = q.Where(v => v.VisitGroupId == null
                ? v.SupervisorId == f.SupervisorId
                : v.VisitGroup!.Parts.Any(p => p.CancelledAt == null && p.SupervisorId == f.SupervisorId));
        if (f.BranchId.HasValue)
            q = q.Where(v => v.BranchId == f.BranchId);
        if (f.TemplateId.HasValue)
            q = q.Where(v => v.VisitGroupId == null
                ? v.TemplateId == f.TemplateId
                : v.VisitGroup!.Parts.Any(p => p.CancelledAt == null && p.TemplateId == f.TemplateId));

        var term = f.Q?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            // Supervisor names live in AspNetUsers (no navigation from Visit) — resolve the ids first.
            var supervisorIds = await userManager.Users
                .Where(u => u.FullName.Contains(term))
                .Select(u => u.Id)
                .ToListAsync(ct);
            q = q.Where(v => supervisorIds.Contains(v.SupervisorId)
                             || (v.VisitGroupId != null && v.VisitGroup!.Parts.Any(p => p.CancelledAt == null && supervisorIds.Contains(p.SupervisorId)))
                             || v.Branch.Name.Contains(term)
                             || (v.Branch.NameEn != null && v.Branch.NameEn.Contains(term)));
        }

        return q;
    }

    /// <summary>The last N days + everything upcoming ("all" = no limit).</summary>
    private static IQueryable<Visit> InPeriod(IQueryable<Visit> q, string period, DateOnly today) =>
        int.TryParse(period, out var days) ? q.Where(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) >= today.AddDays(-days)) : q;

    private static IQueryable<Visit> InMonth(IQueryable<Visit> q, DateOnly monthStart)
    {
        var next = monthStart.AddMonths(1);
        return q.Where(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) >= monthStart && (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) < next);
    }

    private static IQueryable<Visit> WithTab(IQueryable<Visit> q, VisitStatus? status, DateOnly today) =>
        status.HasValue ? q.WithEntryStatus(status.Value, today) : q;

    private static IQueryable<Visit> NewestFirst(IQueryable<Visit> q) =>
        q.OrderByDescending(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate)).ThenByDescending(v => v.Id);

    private static async Task<Dictionary<VisitStatus, int>> CountByStatusAsync(IQueryable<Visit> q, DateOnly today, CancellationToken ct)
    {
        var counts = await q.GroupBy(VisitQueries.EntryStatusExpression(today))
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return Enum.GetValues<VisitStatus>().ToDictionary(s => s, s => counts.FirstOrDefault(c => c.Key == s)?.Count ?? 0);
    }

    private static async Task LoadKpisAsync(VisitsIndexViewModel vm, IQueryable<Visit> filtered, DateOnly today, CancellationToken ct)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var nextMonth = monthStart.AddMonths(1);
        var weekEnd = today.AddDays(7);

        vm.KpiToday = await filtered.WithEntryStatus(VisitStatus.Today, today).CountAsync(ct);
        vm.KpiTodayTotal = await filtered.CountAsync(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) == today, ct);
        vm.KpiCompletedThisMonth = await filtered.WithEntryStatus(VisitStatus.Completed, today)
            .CountAsync(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) >= monthStart && (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) < nextMonth, ct);
        vm.KpiUpcoming7 = await filtered.WithEntryStatus(VisitStatus.Upcoming, today)
            .CountAsync(v => (v.VisitGroupId == null ? v.ScheduledDate : v.VisitGroup!.ScheduledDate) <= weekEnd, ct);
        vm.KpiMissed = await filtered.WithEntryStatus(VisitStatus.Missed, today).CountAsync(ct);
    }

    private static async Task<List<VisitListRow>> ToRowsAsync(
        IQueryable<Visit> q, IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        DateOnly today, bool withFollowingCount, CancellationToken ct)
    {
        var raw = await q.Select(v => new
            {
                v.Id,
                v.ScheduledDate,
                v.SupervisorId,
                v.RecurrenceType,
                v.RecurrenceGroupId,
                v.IsCompleted,
                v.AuditId,
                v.VisitGroupId,
                Score = v.Audit != null ? (decimal?)v.Audit.TotalScore : null,
                v.Template.IncludeInScoring,
                BranchName = (UiLanguage.IsEnglish && v.Branch.NameEn != null ? v.Branch.NameEn : v.Branch.Name),
                TemplateName = (UiLanguage.IsEnglish && v.Template.NameEn != null ? v.Template.NameEn : v.Template.Name)
            })
            .ToListAsync(ct);

        // 2026-10-09: «زيارة مجمّعة» entries — the group's own data and every part (a part cancelled by
        // «إقفال بالأجزاء المكتملة» still counts in "1/3": the group itself is never listed once cancelled).
        var visitGroupIds = raw.Where(r => r.VisitGroupId.HasValue).Select(r => r.VisitGroupId!.Value).Distinct().ToList();
        var groups = visitGroupIds.Count == 0
            ? new Dictionary<int, GroupEntry>()
            : (await context.VisitGroups.AsNoTracking()
                    .Where(g => visitGroupIds.Contains(g.Id))
                    .Select(g => new GroupEntry
                    {
                        Id = g.Id,
                        ScheduledDate = g.ScheduledDate,
                        RecurrenceType = g.RecurrenceType,
                        RecurrenceGroupId = g.RecurrenceGroupId,
                        Status = g.Status,
                        CombinedScore = g.CombinedScore,
                        IsPartial = g.IsPartial,
                        Parts = g.Parts.OrderBy(p => p.Id).Select(p => new GroupPartEntry
                        {
                            SupervisorId = p.SupervisorId,
                            TemplateName = (UiLanguage.IsEnglish && p.Template.NameEn != null ? p.Template.NameEn : p.Template.Name),
                            ScheduledDate = p.ScheduledDate,
                            IsCompleted = p.IsCompleted,
                            IsCancelled = p.CancelledAt != null
                        }).ToList()
                    })
                    .ToListAsync(ct))
                .ToDictionary(g => g.Id);

        var supervisorIds = raw.Select(r => r.SupervisorId)
            .Concat(groups.Values.SelectMany(g => g.Parts).Select(p => p.SupervisorId))
            .Distinct().ToList();
        var names = await userManager.Users
            .Where(u => supervisorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        // "this and all following" counts for the delete modal: the cancellable dates of each
        // recurrence group on the page, counted per row (row date and later).
        var groupDates = new Dictionary<Guid, List<DateOnly>>();
        if (withFollowingCount)
        {
            var groupIds = raw.Where(r => r.RecurrenceGroupId.HasValue && !r.IsCompleted)
                .Select(r => r.RecurrenceGroupId!.Value).Distinct().ToList();
            if (groupIds.Count > 0)
            {
                groupDates = (await context.Visits.Cancellable()
                        .Where(v => v.RecurrenceGroupId != null && groupIds.Contains(v.RecurrenceGroupId.Value))
                        .Select(v => new { GroupId = v.RecurrenceGroupId!.Value, v.ScheduledDate })
                        .ToListAsync(ct))
                    .GroupBy(x => x.GroupId)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.ScheduledDate).ToList());
            }

            // 2026-10-09: the same count for recurring «زيارة مجمّعة» series (VisitGroupRules.Cancellable).
            var seriesIds = groups.Values.Where(g => g.RecurrenceGroupId.HasValue).Select(g => g.RecurrenceGroupId!.Value).Distinct().ToList();
            if (seriesIds.Count > 0)
            {
                foreach (var series in (await context.VisitGroups.Cancellable()
                             .Where(g => g.RecurrenceGroupId != null && seriesIds.Contains(g.RecurrenceGroupId.Value))
                             .Select(g => new { SeriesId = g.RecurrenceGroupId!.Value, g.ScheduledDate })
                             .ToListAsync(ct))
                         .GroupBy(x => x.SeriesId))
                    groupDates[series.Key] = series.Select(x => x.ScheduledDate).ToList();
            }
        }

        return raw.Select(r =>
        {
            if (r.VisitGroupId is int gid && groups.TryGetValue(gid, out var g))
            {
                var open = g.Parts.Where(p => !p.IsCancelled && !p.IsCompleted).ToList();
                var statusDate = open.Count > 0 ? open.Min(p => p.ScheduledDate) : g.ScheduledDate;
                return new VisitListRow
                {
                    Id = r.Id,
                    VisitGroupId = g.Id,
                    ScheduledDate = g.ScheduledDate,
                    BranchName = r.BranchName,
                    SupervisorId = r.SupervisorId,
                    SupervisorName = string.Join("، ", g.Parts.Select(p => names.GetValueOrDefault(p.SupervisorId) ?? "—").Distinct()),
                    TemplateName = string.Join("، ", g.Parts.Select(p => p.TemplateName)),
                    RecurrenceType = g.RecurrenceType.ToString(),
                    Status = VisitQueries.StatusOf(g.Status != VisitGroupStatus.InProgress, statusDate, today),
                    Score = g.CombinedScore,
                    GroupPartsTotal = g.Parts.Count,
                    GroupPartsCompleted = g.Parts.Count(p => p.IsCompleted),
                    GroupIsPartial = g.IsPartial,
                    FollowingCount = g.RecurrenceGroupId is Guid sg && groupDates.TryGetValue(sg, out var gDates)
                        ? gDates.Count(d => d >= g.ScheduledDate)
                        : 0
                };
            }

            return new VisitListRow
            {
                Id = r.Id,
                ScheduledDate = r.ScheduledDate,
                BranchName = r.BranchName,
                SupervisorId = r.SupervisorId,
                SupervisorName = names.GetValueOrDefault(r.SupervisorId) ?? "—",
                TemplateName = r.TemplateName,
                RecurrenceType = r.RecurrenceType.ToString(),
                Status = VisitQueries.StatusOf(r.IsCompleted, r.ScheduledDate, today),
                AuditId = r.AuditId,
                Score = r.IsCompleted ? r.Score : null,
                TemplateIncludedInScoring = r.IncludeInScoring,
                FollowingCount = r.RecurrenceGroupId is Guid rg && groupDates.TryGetValue(rg, out var dates)
                    ? dates.Count(d => d >= r.ScheduledDate)
                    : 0
            };
        }).ToList();
    }

    private sealed class GroupEntry
    {
        public int Id { get; set; }
        public DateOnly ScheduledDate { get; set; }
        public RecurrenceType RecurrenceType { get; set; }
        public Guid? RecurrenceGroupId { get; set; }
        public VisitGroupStatus Status { get; set; }
        public decimal? CombinedScore { get; set; }
        public bool IsPartial { get; set; }
        public List<GroupPartEntry> Parts { get; set; } = new();
    }

    private sealed class GroupPartEntry
    {
        public string SupervisorId { get; set; } = string.Empty;
        public string TemplateName { get; set; } = string.Empty;
        public DateOnly ScheduledDate { get; set; }
        public bool IsCompleted { get; set; }
        public bool IsCancelled { get; set; }
    }
}
