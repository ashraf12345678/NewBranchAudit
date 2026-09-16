using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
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

    public DashboardController(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    [Authorize(Policy = Policies.ViewDashboard)]
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var rows = await BuildBranchRowsAsync();

        var scoredRows = rows.Where(r => r.LastScore.HasValue).ToList();

        var vm = new DashboardViewModel
        {
            Rows = rows,
            TotalBranches = rows.Count,
            OpenTicketsCount = rows.Sum(r => r.OpenTicketsCount),
            HighSeverityOpenTicketsCount = await _context.Tickets
                .CountAsync(t => t.Severity == SeverityLevel.High && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected),
            AverageScore = scoredRows.Count > 0 ? Math.Round(scoredRows.Average(r => r.LastScore!.Value), 2) : null
        };

        return View(vm);
    }

    /// <summary>
    /// Card view of every active branch — the destination the Home page's "إجمالي الفروع" (and
    /// "متوسط السكور") stat boxes link to, per the 2026-09-15 request to make the dashboard boxes
    /// clickable. Same underlying rows as Index()'s table (BuildBranchRowsAsync), just rendered
    /// as boxes with the manager's email included, so each card is a self-contained snapshot:
    /// branch name, branch manager name + email, last audit score, and any open tickets.
    /// </summary>
    [Authorize(Policy = Policies.ViewDashboard)]
    [HttpGet]
    public async Task<IActionResult> BranchesOverview()
    {
        var rows = await BuildBranchRowsAsync();
        return View(new BranchesOverviewViewModel { Branches = rows });
    }

    [Authorize(Policy = Policies.ViewDashboard)]
    [HttpGet]
    public async Task<IActionResult> Admin()
    {
        var supervisors = await _userManager.GetUsersInRoleAsync(nameof(UserRole.Supervisor));

        var vm = new AdminViewModel
        {
            TotalBranches = await _context.Branches.CountAsync(),
            TotalTemplates = await _context.AuditTemplates.CountAsync(),
            TotalSupervisors = supervisors.Count,
            TotalEmployees = await _userManager.Users.CountAsync()
        };
        return View(vm);
    }

    /// <summary>
    /// Branch Manager's own landing page (2026-09-15, "branch health dashboard" request) — a
    /// single-branch KPI view: a smoothed "branch health" score (average of the branch's last 10
    /// submitted audits, distinct from the single most-recent score), the last audit's own score,
    /// open/high-severity ticket counts, a score-over-time trend line, an open-tickets-by-category
    /// breakdown, the 5 most recent tickets, and two quick actions (open a new manual ticket /
    /// jump to the full ticket list). Replaces Tickets/Index as the BranchManager's post-login
    /// page (AccountController.Login) — Tickets/Index is still reachable from the sidebar for the
    /// full list. Uses the ViewTickets policy (not ViewDashboard, which is QualityManager-only)
    /// since a BranchManager needs to reach this.
    ///
    /// Deliberately does NOT show "overdue tasks" or a deadline/priority column the way the
    /// original design mockup did — Ticket has no due-date field anywhere in the model, and
    /// faking one would just be a placeholder number. Flagged for later if due dates get added.
    /// </summary>
    [Authorize(Policy = Policies.ViewTickets)]
    [HttpGet]
    public async Task<IActionResult> BranchHome()
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var user = userId is null ? null : await _userManager.FindByIdAsync(userId);
        var branchId = user?.ManagedBranchId;

        if (branchId is null)
            return View(new BranchHomeViewModel { HasBranch = false });

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId.Value);
        if (branch is null)
            return View(new BranchHomeViewModel { HasBranch = false });

        // آخر 10 زيارات تدقيق: بتغذي كل من "آخر تدقيق" (أول واحدة) و"صحة الفرع" (متوسطها) وخط
        // الأداء (كلها مرتبة بالتاريخ).
        var recentAudits = await _context.Audits
            .Where(a => a.BranchId == branch.Id)
            .OrderByDescending(a => a.VisitDate)
            .Take(10)
            .Select(a => new { a.VisitDate, a.TotalScore })
            .ToListAsync();

        var lastAudit = recentAudits.FirstOrDefault();
        decimal? branchHealth = recentAudits.Count > 0
            ? Math.Round(recentAudits.Average(a => a.TotalScore), 1)
            : null;

        var openTicketsCount = await _context.Tickets
            .CountAsync(t => t.BranchId == branch.Id && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);

        var highSeverityOpenCount = await _context.Tickets
            .CountAsync(t => t.BranchId == branch.Id && t.Severity == SeverityLevel.High
                && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);

        var categoryBreakdown = await _context.Tickets
            .Where(t => t.BranchId == branch.Id && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .GroupBy(t => t.TicketType.Name)
            .Select(g => new CategoryCount { Name = g.Key, Count = g.Count() })
            .OrderByDescending(c => c.Count)
            .ToListAsync();

        var recentTickets = await _context.Tickets
            .Include(t => t.TicketType)
            .Where(t => t.BranchId == branch.Id)
            .OrderByDescending(t => t.CreatedAt)
            .Take(5)
            .Select(t => new TicketRow
            {
                Id = t.Id,
                TicketTypeName = t.TicketType.Name,
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                Description = t.Description,
                CreatedAt = t.CreatedAt,
                BranchId = t.BranchId,
                BranchName = branch.Name
            })
            .ToListAsync();

        // الدونات بيعرض 8 شرايح كحد أقصى (نفس حد الـ categorical palette المستخدم في الـ view) —
        // لو الفئات أكتر، أول 7 بترجع زي ما هي وباقي الفئات بتتجمع في "أخرى" بدل ما تتقطع بصمت.
        if (categoryBreakdown.Count > 8)
        {
            var others = categoryBreakdown.Skip(7).Sum(c => c.Count);
            categoryBreakdown = categoryBreakdown.Take(7)
                .Append(new CategoryCount { Name = "أخرى", Count = others })
                .ToList();
        }

        var vm = new BranchHomeViewModel
        {
            HasBranch = true,
            BranchId = branch.Id,
            BranchName = branch.Name,
            BranchHealthScore = branchHealth,
            AuditsConsideredForHealth = recentAudits.Count,
            LastAuditScore = lastAudit?.TotalScore,
            LastAuditDate = lastAudit?.VisitDate,
            OpenTicketsCount = openTicketsCount,
            HighSeverityOpenCount = highSeverityOpenCount,
            PerformanceTrend = recentAudits
                .OrderBy(a => a.VisitDate)
                .Select(a => new PerformancePoint { Date = a.VisitDate, Score = a.TotalScore })
                .ToList(),
            CategoryBreakdown = categoryBreakdown,
            RecentTickets = recentTickets
        };

        return View(vm);
    }

    /// <summary>
    /// One BranchRow per active branch (name/area, branch-manager name+email, last audit score,
    /// open tickets count) — shared by Index() (rendered as a table) and BranchesOverview()
    /// (rendered as cards) so both views stay in sync from a single query path.
    /// </summary>
    private async Task<List<BranchRow>> BuildBranchRowsAsync()
    {
        var branches = await _context.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync();

        // مدير كل فرع، لو موجود: مستخدمين بدور BranchManager مربوطين بالفرع عن طريق ManagedBranchId
        var branchManagers = await _userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager));
        var managerByBranchId = branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var rows = new List<BranchRow>();

        foreach (var branch in branches)
        {
            var lastAudit = await _context.Audits
                .Where(a => a.BranchId == branch.Id)
                .OrderByDescending(a => a.SubmittedAt)
                .FirstOrDefaultAsync();

            var openTickets = await _context.Tickets
                .CountAsync(t => t.BranchId == branch.Id && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);

            managerByBranchId.TryGetValue(branch.Id, out var manager);

            rows.Add(new BranchRow
            {
                BranchId = branch.Id,
                BranchName = branch.Name,
                AreaRegion = branch.City,
                BranchManagerName = manager?.FullName,
                BranchManagerEmail = manager?.Email,
                LastScore = lastAudit?.TotalScore,
                LastAuditId = lastAudit?.Id,
                LastVisitDate = lastAudit?.VisitDate,
                OpenTicketsCount = openTickets
            });
        }

        return rows;
    }
}
