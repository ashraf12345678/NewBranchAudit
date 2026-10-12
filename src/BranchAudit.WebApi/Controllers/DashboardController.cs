using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// The cross-branch Home page + Admin hub (QualityManager), plus the Branch Manager's own
/// single-branch home dashboard (BranchHome, added 2026-09-15). Not a CRUD resource itself — it
/// only aggregates counts/rows from Branches/Audits/Tickets — so it stays a small controller of
/// its own rather than being forced under one of the resource controllers. Authorization moved
/// from a class-level [Authorize] to per-action attributes when BranchHome was added, since it
/// needed a different (broader) policy than the rest of this controller.
/// </summary>
public class DashboardController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IVisitRecurrenceService _visitTopUp;
    private readonly IQualityDashboardService _qualityDashboard;
    private readonly IOperationsHomeService _operationsHome;
    private readonly IDecisionInboxService _decisionInbox;

    public DashboardController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IVisitRecurrenceService visitTopUp,
        IQualityDashboardService qualityDashboard, IOperationsHomeService operationsHome, IDecisionInboxService decisionInbox)
    {
        _context = context;
        _userManager = userManager;
        _visitTopUp = visitTopUp;
        _qualityDashboard = qualityDashboard;
        _operationsHome = operationsHome;
        _decisionInbox = decisionInbox;
    }

    // 2026-09-16: ViewExecutiveDashboard, not ViewDashboard — this is the read-only cross-branch
    // Home page, which CEO also needs to reach (CEO never gets ViewDashboard, the admin hub).
    [Authorize(Policy = Policies.ViewExecutiveDashboard)]
    [HttpGet]
    public async Task<IActionResult> Index(string? range, string? city, string? dtab, [FromServices] IAuthorizationService authorization)
    {
        // 2026-09-29: QualityManager gets the redesigned dashboard (docs/design/qm-dashboard) —
        // its own view model + view. CEO/Operations/Maintenance keep everything below unchanged.
        // 2026-10-09 (positions plan, phase 2): the variant comes from a permission, not the role.
        if ((await authorization.AuthorizeAsync(User, Policies.ViewQualityDashboard)).Succeeded)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null)
                return Challenge();

            // نفس الـ lazy top-up اللي SupervisorHome بيعمله، عشان "زيارات اليوم" تشمل التكرارات.
            await _visitTopUp.TopUpRecurringVisitsAsync();
            var qm = await _qualityDashboard.BuildAsync(user, range, city);
            // 2026-10-07: «صندوق القرارات» replaces the «تذاكر بانتظار اعتمادك» card (no «دفع» tab — Ops only).
            qm.DecisionInbox = await _decisionInbox.BuildAsync(User, Url.Action(nameof(Index))!, dtab);
            return View("_QualityManagerDashboard", qm);
        }

        // 2026-10-07: the Operations Manager's own home («لوحة مدير التشغيل», docs/design/operations-manager). Same
        // route/landing page as before (LandingPage → Dashboard/Index); CEO/MaintenanceManager keep the page below.
        if ((await authorization.AuthorizeAsync(User, Policies.ViewOperationsDashboard)).Succeeded)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null)
                return Challenge();
            return View("OperationsHome", await _operationsHome.BuildAsync(User, user, Url.Action(nameof(Index))!, dtab));
        }

        var rows = await BuildBranchRowsAsync();

        var scoredRows = rows.Where(r => r.LastScore.HasValue).ToList();

        // 2026-09-16: two company-wide open-ticket breakdowns, added so this shared Home page can
        // show a role-specific insight panel (QualityManager gets the category donut, Operations/
        // MaintenanceManager get the region ranking — see Index.cshtml) without a second query
        // round-trip from the view. Same "fold anything past the top 7 into أخرى" rule as
        // BranchHomeViewModel.CategoryBreakdown, just company-wide instead of one branch.
        var categoryBreakdown = await _context.Tickets
            .Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .GroupBy(t => (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name))
            .Select(g => new CategoryCount { Name = g.Key, Count = g.Count() })
            .OrderByDescending(c => c.Count)
            .ToListAsync();
        if (categoryBreakdown.Count > 8)
        {
            var others = categoryBreakdown.Skip(7).Sum(c => c.Count);
            categoryBreakdown = categoryBreakdown.Take(7)
                .Append(new CategoryCount { Name = UiText.T("أخرى"), Count = others })
                .ToList();
        }

        // No separate Area/Region entity exists in this app — Branch.City is the closest real
        // field, so "by region" here means "by branch city" (nulls fold into "غير محدد").
        var regionBreakdown = await _context.Tickets
            .Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .GroupBy(t => t.Branch.City)
            .Select(g => new CategoryCount { Name = g.Key ?? UiText.T("غير محدد"), Count = g.Count() })
            .OrderByDescending(c => c.Count)
            .ToListAsync();

        // 2026-09-19: company-wide score trend for the new line chart on the Home page — one
        // point per distinct visit-date with at least one submitted Audit (any branch), that
        // date's audits averaged. Last 15 such dates, oldest first (so the chart reads left-to-
        // right chronologically like BranchHome's per-branch trend).
        // 2026-10-09: ScoredResults — a «زيارة مجمّعة» counts once (its combined score), never its parts.
        var scoreTrendRaw = await ScoredResults.Of(_context) // 2026-10-02: القوالب غير المحتسبة برّه المتوسط
            .GroupBy(a => a.VisitDate.Date)
            .Select(g => new { Date = g.Key, AvgScore = g.Average(a => a.TotalScore) })
            .OrderByDescending(g => g.Date)
            .Take(15)
            .ToListAsync();
        var scoreTrend = scoreTrendRaw
            .OrderBy(g => g.Date)
            .Select(g => new PerformancePoint { Date = g.Date, Score = Math.Round(g.AvgScore, 1) })
            .ToList();

        // 2026-09-19: 10 most recent audits company-wide, for the new "أحدث عمليات التدقيق" table.
        var recentAuditsRaw = await _context.Audits
            .Include(a => a.Branch)
            .OrderByDescending(a => a.SubmittedAt)
            .Take(10)
            .Select(a => new { a.Id, BranchName = (UiLanguage.IsEnglish && a.Branch.NameEn != null ? a.Branch.NameEn : a.Branch.Name), a.SupervisorId, a.VisitDate, a.TotalScore })
            .ToListAsync();

        var recentSupervisorIds = recentAuditsRaw.Select(a => a.SupervisorId).Distinct().ToList();
        var recentSupervisorNameById = new Dictionary<string, string>();
        foreach (var id in recentSupervisorIds)
        {
            var supervisorUser = await _userManager.FindByIdAsync(id);
            if (supervisorUser is not null)
                recentSupervisorNameById[id] = supervisorUser.FullName;
        }

        var recentAudits = recentAuditsRaw.Select(a => new RecentAuditRow
        {
            AuditId = a.Id,
            BranchName = a.BranchName,
            SupervisorName = recentSupervisorNameById.TryGetValue(a.SupervisorId, out var name) ? name : UiText.T("غير معروف"),
            VisitDate = a.VisitDate,
            TotalScore = a.TotalScore
        }).ToList();

        var vm = new DashboardViewModel
        {
            Rows = rows,
            TotalBranches = rows.Count,
            OpenTicketsCount = rows.Sum(r => r.OpenTicketsCount),
            HighSeverityOpenTicketsCount = await _context.Tickets
                .CountAsync(t => t.Severity == SeverityLevel.High && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected),
            AverageScore = scoredRows.Count > 0 ? Math.Round(scoredRows.Average(r => r.LastScore!.Value), 2) : null,
            CategoryBreakdown = categoryBreakdown,
            RegionBreakdown = regionBreakdown,
            ScoreTrend = scoreTrend,
            RecentAudits = recentAudits
        };

        return View(vm);
    }

    /// <summary>
    /// 2026-09-30: the QualityManager dashboard's filters without a page reload — returns only the
    /// HTML of the parts a filter affects (swapped in by the dashboard script):
    /// part=period (?range) → range filter + compliance card + top violations;
    /// part=branches (?city) → branch table. Only those parts' queries run.
    /// </summary>
    [Authorize(Policy = Policies.ViewExecutiveDashboard)]
    [HttpGet]
    public async Task<IActionResult> QualityPart(string? part, string? range, string? city, [FromServices] IAuthorizationService authorization)
    {
        if (!(await authorization.AuthorizeAsync(User, Policies.ViewQualityDashboard)).Succeeded)
            return Forbid();

        return part switch
        {
            "period" => PartialView("_QmPeriodParts", await _qualityDashboard.BuildPeriodAsync(range)),
            "branches" => PartialView("_QmBranchTable", await _qualityDashboard.BuildBranchTableAsync(range, city)),
            _ => BadRequest()
        };
    }

    /// <summary>
    /// Card view of every active branch — the destination the Home page's "إجمالي الفروع" (and
    /// "متوسط السكور") stat boxes link to, per the 2026-09-15 request to make the dashboard boxes
    /// clickable. Same underlying rows as Index()'s table (BuildBranchRowsAsync), just rendered
    /// as boxes with the manager's email included, so each card is a self-contained snapshot:
    /// branch name, branch manager name + email, last audit score, and any open tickets.
    /// </summary>
    // 2026-10-02: redesigned as «مراقبة الفروع» (docs/design/branch-monitor) — same route + policy;
    // task buttons only for department managers (TasksController.Create still enforces that).
    [Authorize(Policy = Policies.ViewExecutiveDashboard)]
    [HttpGet]
    public async Task<IActionResult> BranchesOverview([FromServices] IAuthorizationService authorization)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        var rows = await BuildBranchRowsAsync();
        return View(new BranchesOverviewViewModel
        {
            Branches = rows,
            LastExamByBranch = await AssessmentQueries.LastResultByBranchAsync(_context, _userManager.Users),
            CanCreateTasks = user.ManagedDepartmentId.HasValue,
            CanViewReports = (await authorization.AuthorizeAsync(User, Policies.ViewAnyVisit)).Succeeded
        });
    }

    /// <summary>
    /// 2026-10-02: one branch's profile (opened from the «مراقبة الفروع» card) — branch info, last
    /// score ring, manager contact, KPI tiles, score trend, and every visit of the branch with the
    /// Visits/Index filters. The visits come from VisitListQuery with BranchId forced to this branch
    /// (any branchId in the query string is ignored). Same policy as the monitoring page, plus the
    /// IBranchAccessService scope check. Schedule/edit/cancel/export only for ManageVisits.
    /// </summary>
    [Authorize(Policy = Policies.ViewExecutiveDashboard)]
    [HttpGet]
    public async Task<IActionResult> Branch(int id, [FromQuery] VisitListFilter filter, string? returnUrl,
        [FromServices] IBranchAccessService branchAccess, [FromServices] IAuthorizationService authorization)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id && b.IsActive);
        if (branch is null)
            return NotFound();
        if (!await branchAccess.CanAccessBranchAsync(id))
            return Forbid();

        var ct = HttpContext.RequestAborted;
        var today = AppClock.Today;
        var canManageVisits = (await authorization.AuthorizeAsync(User, Policies.ManageVisits)).Succeeded;

        // الزيارات: نفس استعلام Visits/Index بالظبط، والفرع مفروض من السيرفر (أي branchId في الرابط بيتجاهل).
        await _visitTopUp.TopUpRecurringVisitsAsync();
        filter.BranchId = id;
        filter.View = null;
        filter.Month = null;
        var visits = await VisitListQuery.BuildIndexAsync(_context, _userManager, filter, ct);
        await VisitListQuery.LoadOptionsAsync(visits, _context, _userManager, ct);
        visits.CreateInput = new VisitCreateInput { BranchId = id };

        // عدد التذاكر المتولدة من تدقيق كل زيارة في الصفحة الحالية بس (≤ 25) — استعلام واحد.
        var auditIds = visits.Rows.Where(r => r.AuditId.HasValue).Select(r => r.AuditId!.Value).ToList();
        if (auditIds.Count > 0)
        {
            var ticketsByAudit = await _context.Tickets
                .Where(t => t.SourceAuditAnswer != null && auditIds.Contains(t.SourceAuditAnswer.AuditId))
                .GroupBy(t => t.SourceAuditAnswer!.AuditId)
                .Select(g => new { AuditId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.AuditId, x => x.Count, ct);
            foreach (var r in visits.Rows)
                r.GeneratedTicketsCount = r.AuditId is int a ? ticketsByAudit.GetValueOrDefault(a) : 0;
        }

        // آخر 10 تدقيقات محتسبة: الحلقة + الفرق عن السابق + خط الاتجاه (نفس ترتيب BranchRowsQuery).
        // 2026-10-09: ScoredResults — a «زيارة مجمّعة» is one result (its combined score), its parts never count.
        var recentScored = await ScoredResults.Of(_context)
            .Where(a => a.BranchId == id)
            .OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id)
            .Take(10)
            .Select(a => new { a.Id, a.IsGroup, a.VisitDate, a.TotalScore })
            .ToListAsync(ct);

        // متوسط السكور في الفترة المختارة (آخر N يوم؛ "all" = من غير حد).
        var periodScored = ScoredResults.Of(_context).Where(a => a.BranchId == id);
        // 2026-10-09: a «زيارة مجمّعة» is one completed visit (its lead part, once the group is closed).
        var periodVisits = _context.Visits.NotCancelled().OneEntryPerGroup().Where(v => v.BranchId == id).WithEntryStatus(VisitStatus.Completed, today);
        if (int.TryParse(filter.EffectivePeriod, out var days))
        {
            var from = today.AddDays(-days);
            var fromDateTime = from.ToDateTime(TimeOnly.MinValue);
            periodScored = periodScored.Where(a => a.VisitDate >= fromDateTime);
            periodVisits = periodVisits.Where(v => v.ScheduledDate >= from);
        }
        var periodScores = await periodScored.Select(a => a.TotalScore).ToListAsync(ct);

        var lastVisit = await _context.Audits
            .Where(a => a.BranchId == id)
            .OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id)
            .Select(a => new { a.Id, a.VisitDate })
            .FirstOrDefaultAsync(ct);

        var manager = (await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome))
            .FirstOrDefault(u => u.ManagedBranchId == id);

        var vm = new BranchProfileViewModel
        {
            BranchId = branch.Id,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            BranchCode = branch.Code,
            City = branch.City,
            Address = branch.Address,
            LastScore = recentScored.FirstOrDefault()?.TotalScore,
            PreviousScore = recentScored.Count > 1 ? recentScored[1].TotalScore : null,
            LastScoredAuditId = recentScored.FirstOrDefault() is { IsGroup: false } lastSingle ? lastSingle.Id : null,
            LastScoredVisitGroupId = recentScored.FirstOrDefault() is { IsGroup: true } lastGroup ? lastGroup.Id : null,
            ManagerName = manager?.FullName,
            ManagerPhone = manager?.PhoneNumber,
            ManagerEmail = manager?.Email,
            PeriodAverageScore = periodScores.Count > 0 ? periodScores.Average() : null,
            PeriodScoredAuditsCount = periodScores.Count,
            PeriodCompletedVisits = await periodVisits.CountAsync(ct),
            LastVisitDate = lastVisit?.VisitDate,
            LastVisitAuditId = lastVisit?.Id,
            NextVisitDate = await _context.Visits.UpcomingForBranch(id, today)
                .OrderBy(v => v.ScheduledDate)
                .Select(v => (DateOnly?)v.ScheduledDate)
                .FirstOrDefaultAsync(ct),
            OpenTicketsCount = await _context.Tickets
                .CountAsync(t => t.BranchId == id && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected, ct),
            OpenTasksCount = await _context.WorkTasks
                .CountAsync(t => t.BranchId == id && t.Status != WorkTaskStatus.Done && !t.IsArchived, ct),
            Trend = recentScored
                .AsEnumerable().Reverse()
                .Select(a => new PerformancePoint { Date = a.VisitDate, Score = a.TotalScore })
                .ToList(),
            Visits = visits,
            CanCreateTasks = user.ManagedDepartmentId.HasValue,
            CanViewReports = (await authorization.AuthorizeAsync(User, Policies.ViewAnyVisit)).Succeeded,
            CanManageVisits = canManageVisits,
            CanCreateTickets = (await authorization.AuthorizeAsync(User, Policies.CreateTickets)).Succeeded,
            LastExam = (await AssessmentQueries.LastResultByBranchAsync(_context, _userManager.Users, new[] { id })).GetValueOrDefault(id),
            ReturnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? returnUrl
                : Url.Action(nameof(BranchesOverview))!
        };

        return View(vm);
    }

    // 2026-09-19: ViewAdminHub, not ViewDashboard — this needs to also admit SystemAdmin
    // (narrowly scoped to the admin-area resource screens this hub links into), but
    // ViewDashboard also gates InvoicesController, which SystemAdmin should NOT reach. See
    // Policies.ViewAdminHub's doc comment.
    [Authorize(Policy = Policies.ViewAdminHub)]
    [HttpGet]
    public async Task<IActionResult> Admin()
    {
        var supervisors = await PermissionHolders.UsersAsync(_context, _userManager, Policies.SubmitVisits);

        // 2026-09-19: كل فرع لازم يكون له مدير من دلوقتي (BranchesController.Create/Update)، لكن
        // فرع اتعمل قبل القاعدة دي ممكن يكون لسه من غيره — نحسب العدد هنا عشان نظهر تنبيه بدل ما
        // نخفي الفجوة دي بصمت.
        var branchManagers = await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome);
        var managedBranchIds = branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .Select(u => u.ManagedBranchId!.Value)
            .ToHashSet();
        var unassignedBranchesCount = await _context.Branches
            .CountAsync(b => b.IsActive && !managedBranchIds.Contains(b.Id));

        var vm = new AdminViewModel
        {
            TotalBranches = await _context.Branches.CountAsync(b => b.IsActive),
            TotalTemplates = await _context.AuditTemplates.CountAsync(t => t.IsActive),
            TotalTicketTypes = await _context.TicketTypes.CountAsync(t => t.IsActive),
            TotalSupervisors = supervisors.Count,
            TotalEmployees = await _userManager.Users.CountAsync(),
            TotalDepartments = await _context.Departments.CountAsync(),
            TotalInvoices = await _context.Invoices.CountAsync(),
            UnassignedBranchesCount = unassignedBranchesCount,
            LogoUrl = await _context.CompanySettings.Select(s => s.LogoUrl).FirstOrDefaultAsync(),
            WatermarkUrl = await _context.CompanySettings.Select(s => s.WatermarkUrl).FirstOrDefaultAsync(),
            WatermarkOpacityPercent = CompanyLogoService.ClampWatermarkOpacity(
                await _context.CompanySettings.Select(s => (int?)s.WatermarkOpacityPercent).FirstOrDefaultAsync()
                ?? CompanyLogoService.DefaultWatermarkOpacityPercent),
            ShowNextVisitToBranchManager = await _context.CompanySettings.Select(s => s.ShowNextVisitToBranchManager).FirstOrDefaultAsync(),
            AllowAuditRevisit = await _context.CompanySettings.Select(s => s.AllowAuditRevisit).FirstOrDefaultAsync(), // 2026-10-09 TEMPORARY
            CompanyName = await _context.CompanySettings.Select(s => s.CompanyName).FirstOrDefaultAsync()
        };
        return View(vm);
    }

    /// <summary>
    /// Branch Manager's own landing page. 2026-10-02 redesign (docs/design/branch-manager-home):
    /// greeting + rank, KPIs, «مطلوب منك النهارده» (the «مهامي» items by priority), recurring failed
    /// items, category scores, optional next visit and quick contacts — all built by
    /// Services/BranchHomeService for the caller's own ManagedBranchId (never a branch id from the
    /// query string). Same route and ViewTickets policy as before; no linked branch → the
    /// "no branch linked" empty state.
    /// </summary>
    [Authorize(Policy = Policies.ViewTickets)]
    [HttpGet]
    public async Task<IActionResult> BranchHome([FromServices] IBranchHomeService branchHome)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        return View(await branchHome.BuildAsync(user, User, Url, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Supervisor's own landing page (2026-09-16, matches the "give each role its own home"
    /// pattern started by BranchHome) — a field-work KPI view: active branches, visits done
    /// this month, upcoming scheduled visits, a smoothed recent-average score (last up to 10
    /// audits, any branch), the 5 most recent visits, and (2026-09-19) up to 5 upcoming
    /// scheduled visits with a "start audit" shortcut. Reuses VisitRow (Models/
    /// VisitsViewModels.cs, same namespace) rather than duplicating it.
    ///
    /// Deliberately does not show anything like the reference mockup's "مهام مؤجلة"/weather
    /// tiles — there's no task/deadline concept anywhere in the data model (same reasoning as
    /// BranchHome's missing "overdue tasks" tile), so every tile here is a real, computed number.
    /// </summary>
    [Authorize(Policy = Policies.ViewOwnDashboard)]
    [HttpGet]
    public async Task<IActionResult> SupervisorHome()
    {
        var supervisorId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

        // 2026-09-19: قبل ما نقرا الزيارات القادمة، اتأكد إن أي مجموعة تكرار قربت تخلص اتجدد —
        // انظر VisitRecurrenceService's doc comment ليه ده هنا بالظبط (lazy top-up on read).
        await _visitTopUp.TopUpRecurringVisitsAsync();

        // 2026-09-19: AppClock.Today — see its own doc comment for why not DateTime.UtcNow.
        var todayDateOnly = AppClock.Today;
        var upcomingVisitsAll = await _context.Visits
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .UpcomingFor(supervisorId, todayDateOnly)
            .OrderBy(v => v.ScheduledDate)
            .Select(v => new ScheduledVisitRow
            {
                Id = v.Id,
                BranchId = v.BranchId,
                BranchName = (UiLanguage.IsEnglish && v.Branch.NameEn != null ? v.Branch.NameEn : v.Branch.Name),
                TemplateName = (UiLanguage.IsEnglish && v.Template.NameEn != null ? v.Template.NameEn : v.Template.Name),
                ScheduledDate = v.ScheduledDate,
                RecurrenceType = v.RecurrenceType.ToString(),
                IsCompleted = v.IsCompleted,
                AuditId = v.AuditId,
                VisitGroupId = v.VisitGroupId
            })
            .ToListAsync();

        await VisitGroupContext.FillAsync(_context, _userManager, upcomingVisitsAll, supervisorId); // 2026-10-09

        var today = AppClock.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var visitsThisMonth = await _context.Audits
            .CountAsync(a => a.SupervisorId == supervisorId && a.VisitDate >= monthStart);

        var activeBranchesCount = await _context.Branches.CountAsync(b => b.IsActive);

        // جدول "أحدث الزيارات": آخر 5 تدقيقات من أي قالب (القائمة بتعرض كل حاجة).
        var recentAudits = await _context.Audits
            .Include(a => a.Branch)
            .Where(a => a.SupervisorId == supervisorId)
            .OrderByDescending(a => a.SubmittedAt)
            .Take(5)
            .Select(a => new { a.Id, Name = (UiLanguage.IsEnglish && a.Branch.NameEn != null ? a.Branch.NameEn : a.Branch.Name), a.VisitDate, a.TotalScore })
            .ToListAsync();

        // "متوسط آخر التدقيقات": آخر 10 تدقيقات محتسبة بس (2026-10-02، AuditTemplate.IncludeInScoring).
        // 2026-10-09: ScoredResults — a closed «زيارة مجمّعة» the supervisor took part in counts once
        // (its combined score); their part's own audit doesn't count on top of it.
        var recentScores = await ScoredResults.Of(_context, supervisorId)
            .OrderByDescending(a => a.SubmittedAt)
            .Take(10)
            .Select(a => a.TotalScore)
            .ToListAsync();

        var vm = new SupervisorHomeViewModel
        {
            ActiveBranchesCount = activeBranchesCount,
            VisitsThisMonthCount = visitsThisMonth,
            UpcomingVisitsCount = upcomingVisitsAll.Count,
            RecentAverageScore = recentScores.Count > 0 ? Math.Round(recentScores.Average(), 1) : null,
            AuditsConsideredForAverage = recentScores.Count,
            RecentVisits = recentAudits.Select(a => new VisitRow
            {
                AuditId = a.Id,
                BranchName = a.Name,
                VisitDate = a.VisitDate,
                TotalScore = a.TotalScore
            }).ToList(),
            UpcomingVisits = upcomingVisitsAll.Take(5).ToList()
        };

        return View(vm);
    }

    /// <summary>
    /// One BranchRow per active branch — shared by Index() (rendered as a table) and
    /// BranchesOverview() (rendered as cards). 2026-09-29: the query itself moved to
    /// Services/BranchRowsQuery (set-based, no more two queries per branch) so the QualityManager
    /// dashboard reuses the same rows.
    /// </summary>
    private Task<List<BranchRow>> BuildBranchRowsAsync() => BranchRowsQuery.BuildAsync(_context, _userManager);
}
