using System.Linq.Expressions;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Controllers;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>2026-10-13: who is asking — resolved once per request and passed to every TicketListQuery / TicketStatsService call.</summary>
public sealed class TicketQueryContext
{
    public ScopeSpec Spec { get; init; } = ScopeSpec.All;
    public ApplicationUser? User { get; init; }
    public int? ManagedDepartmentId => User?.ManagedDepartmentId;

    /// <summary>The «فروعه» branches the caller resolves tickets for / confirms maintenance work for (IHierarchyResolver).</summary>
    public HashSet<int> ResolveBranchIds { get; init; } = new();
    public HashSet<int> ConfirmBranchIds { get; init; } = new();
    public bool CanValidate { get; init; }
    public bool CanResolveAny { get; init; }

    /// <summary>Holds ViewBranchHome (own-branch tickets): no branch column / filters, no «أكثر الفروع تذاكر».</summary>
    public bool IsBranchManager { get; init; }
}

/// <summary>
/// 2026-10-13: THE ticket-list query of the Tickets page — used by Tickets/Index, Results, Stats (through
/// TicketStatsService) and the hero counts. Never write the filtering twice.
///   • <see cref="Scoped"/> = the ViewTickets scope exactly as TicketsController.Index had it (ScopeAsync + the department
///     the caller manages), applied before any filter.
///   • <see cref="ApplyPlace"/> = city + branch (they affect stats AND table); <see cref="ApplyTable"/> = everything else.
///   • Row actions (resolve / confirm / approve) = <see cref="SetActions"/> — TicketsController.CanResolveTicket plus the
///     existing confirm / validate conditions. «بانتظار قراري» runs the same method over light rows, never a SQL copy.
/// </summary>
public class TicketListQuery
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IOrgScopeService _scope;
    private readonly IHierarchyResolver _hierarchy;
    private readonly IAuthorizationService _authorization;
    private readonly IPermissionService _permissions;

    public TicketListQuery(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IOrgScopeService scope,
        IHierarchyResolver hierarchy, IAuthorizationService authorization, IPermissionService permissions)
    {
        _context = context;
        _userManager = userManager;
        _scope = scope;
        _hierarchy = hierarchy;
        _authorization = authorization;
        _permissions = permissions;
    }

    /// <summary>"Still open" — the same definition as every other open-ticket count.</summary>
    public static readonly Expression<Func<Ticket, bool>> IsOpen = t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected;

    /// <summary>Ticket.IsOverdue in SQL form (DueDate is a business date: DateOnly(DueDate) &lt; today ⇔ DueDate &lt; today 00:00).</summary>
    public static Expression<Func<Ticket, bool>> IsOverdueOn(DateOnly today)
    {
        var todayStart = today.ToDateTime(TimeOnly.MinValue);
        return t => t.DueDate != null && t.DueDate < todayStart && t.Status != TicketStatus.Closed;
    }

    public async Task<TicketQueryContext> ContextAsync(ClaimsPrincipal principal)
    {
        var userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var user = userId is null ? null : await _userManager.FindByIdAsync(userId);
        return new TicketQueryContext
        {
            Spec = await _scope.ScopeAsync(principal, Policies.ViewTickets),
            User = user,
            ResolveBranchIds = user is null ? new HashSet<int>() : await _hierarchy.ActorBranchIdsAsync(user, Policies.ResolveTickets),
            ConfirmBranchIds = user is null ? new HashSet<int>() : await _hierarchy.ActorBranchIdsAsync(user, Policies.ConfirmMaintenanceWork),
            CanValidate = (await _authorization.AuthorizeAsync(principal, Policies.ValidateTickets)).Succeeded,
            CanResolveAny = (await _authorization.AuthorizeAsync(principal, Policies.ResolveTickets)).Succeeded,
            IsBranchManager = (await _authorization.AuthorizeAsync(principal, Policies.ViewBranchHome)).Succeeded
        };
    }

    /// <summary>The ViewTickets scope (unchanged from the old Index): All, or the «فروعه» branches, or tickets routed to the
    /// scope's / the managed department, or tickets created by someone the scope covers.</summary>
    public IQueryable<Ticket> Scoped(TicketQueryContext ctx, IQueryable<Ticket>? source = null)
    {
        var query = source ?? _context.Tickets;
        if (ctx.Spec.IsAll)
            return query;
        var branchIds = ctx.Spec.BranchIds;
        var userIds = ctx.Spec.UserIds;
        var scopeDepartmentId = ctx.Spec.DepartmentId;
        var managedDepartmentId = ctx.ManagedDepartmentId;
        return query.Where(t => branchIds.Contains(t.BranchId)
            || (managedDepartmentId.HasValue && t.AssignedToDepartmentId == managedDepartmentId)
            || (scopeDepartmentId.HasValue && t.AssignedToDepartmentId == scopeDepartmentId)
            || (t.CreatedById != null && userIds.Contains(t.CreatedById)));
    }

    /// <summary>City + branch — the filters shared by the stats and the table.</summary>
    public static IQueryable<Ticket> ApplyPlace(IQueryable<Ticket> query, TicketsFilter f)
    {
        if (f.City is { } city)
            query = query.Where(t => t.Branch.City == city);
        if (f.Branch is { } branchId)
            query = query.Where(t => t.BranchId == branchId);
        return query;
    }

    /// <summary>Every table-only filter except the status tab and «بانتظار قراري».</summary>
    public static IQueryable<Ticket> ApplyTable(IQueryable<Ticket> query, TicketsFilter f)
    {
        if (f.Sev.Count > 0)
        {
            var levels = f.Sev.Select(Enum.Parse<SeverityLevel>).ToList();
            query = query.Where(t => levels.Contains(t.Severity));
        }
        if (f.Type is { } typeId)
            query = query.Where(t => t.TicketTypeId == typeId);
        if (f.Handler == TicketsFilter.HandlerBranchManager)
            query = query.Where(t => t.AssignedToDepartmentId == null);
        else if (f.HandlerDepartmentId is { } departmentId)
            query = query.Where(t => t.AssignedToDepartmentId == departmentId);
        if (f.FromDate is { } from)
        {
            var fromUtc = AppClock.StartOfDayUtc(from);
            query = query.Where(t => t.CreatedAt >= fromUtc);
        }
        if (f.ToDate is { } to)
        {
            var toUtc = AppClock.StartOfDayUtc(to.AddDays(1));
            query = query.Where(t => t.CreatedAt < toUtc);
        }
        if (f.Overdue)
            query = query.Where(IsOverdueOn(AppClock.Today));
        if (f.Q is { } q)
        {
            // «T-142» / «#142» / «142» → the ticket number; any text → branch, type, description.
            var digits = q.TrimStart('T', 't', '-', '#', ' ');
            int? number = int.TryParse(digits, out var n) ? n : null;
            query = query.Where(t => (number != null && t.Id == number)
                || (t.Description != null && t.Description.Contains(q))
                || t.Branch.Name.Contains(q) || (t.Branch.NameEn != null && t.Branch.NameEn.Contains(q))
                || t.TicketType.Name.Contains(q) || (t.TicketType.NameEn != null && t.TicketType.NameEn.Contains(q)));
        }
        return query;
    }

    public IQueryable<Ticket> ApplyStatus(IQueryable<Ticket> query, string? status)
    {
        if (status is null)
            return query;
        if (status == TicketsFilter.StatusActive)
            return query.Where(IsOpen);
        if (status == TicketsFilter.StatusAwaitingClose)
        {
            var closing = ClosureQueue.AwaitingClosure(_context);
            return query.Where(t => closing.Any(c => c.Id == t.Id));
        }
        var value = Enum.Parse<TicketStatus>(status);
        return query.Where(t => t.Status == value);
    }

    /// <summary>The row buttons — one rule for the table, the side panel and «بانتظار قراري». CanResolve =
    /// TicketsController.CanResolveTicket (also used by Resolve/Details); confirm / validate = the conditions the old
    /// Index used (the POSTs re-check them).</summary>
    public static void SetActions(TicketRow t, TicketQueryContext ctx)
    {
        t.CanResolve = t.WorkOrderId is null
            && TicketsController.CanResolveTicket(t.AssignedToDepartmentId, t.Status, ctx.ResolveBranchIds.Contains(t.BranchId), ctx.ManagedDepartmentId);
        t.CanConfirmMaintenance = t.WorkOrderStage == WorkOrderStage.BranchConfirmation && ctx.ConfirmBranchIds.Contains(t.BranchId);
        t.CanValidateClose = ctx.CanValidate && t.Status == nameof(TicketStatus.Resolved)
            && (t.WorkOrderStage is null || t.WorkOrderStage == WorkOrderStage.Closure);
    }

    /// <summary>«بانتظار قراري»: the ids in <paramref name="query"/> where <see cref="SetActions"/> gives the caller a button.
    /// Light columns only. Closed / rejected tickets are skipped up front — no row action applies to them.</summary>
    public async Task<List<int>> AwaitingMeIdsAsync(IQueryable<Ticket> query, TicketQueryContext ctx, CancellationToken ct = default)
    {
        var rows = await query.Where(IsOpen)
            .Select(t => new
            {
                t.Id,
                t.Status,
                t.BranchId,
                t.AssignedToDepartmentId,
                WorkOrder = _context.WorkOrders.Where(w => w.TicketId == t.Id).Select(w => new { w.Id, w.Stage }).FirstOrDefault()
            })
            .ToListAsync(ct);
        var ids = new List<int>();
        foreach (var r in rows)
        {
            var row = new TicketRow
            {
                Id = r.Id,
                Status = r.Status.ToString(),
                BranchId = r.BranchId,
                AssignedToDepartmentId = r.AssignedToDepartmentId,
                WorkOrderId = r.WorkOrder?.Id,
                WorkOrderStage = r.WorkOrder?.Stage
            };
            SetActions(row, ctx);
            if (row.CanAct)
                ids.Add(r.Id);
        }
        return ids;
    }

    public async Task<TicketFilterOptions> OptionsAsync(TicketQueryContext ctx, CancellationToken ct = default)
    {
        var branches = _context.Branches.AsQueryable();
        if (ctx.Spec.IsAll)
            branches = branches.Where(b => b.IsActive);
        else
        {
            var ids = ctx.Spec.BranchIds;
            branches = branches.Where(b => ids.Contains(b.Id));
        }
        var branchList = await branches
            .Select(b => new TicketOption { Id = b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name, City = b.City })
            .ToListAsync(ct);
        foreach (var b in branchList)
            b.City = string.IsNullOrWhiteSpace(b.City) ? null : b.City.Trim();
        return new TicketFilterOptions
        {
            ShowBranches = !ctx.IsBranchManager,
            Branches = branchList.OrderBy(b => b.Name).ToList(),
            Cities = branchList.Where(b => b.City != null).Select(b => b.City!).Distinct().OrderBy(c => c).ToList(),
            Types = await _context.TicketTypes.Where(tt => tt.IsActive)
                .Select(tt => new TicketOption { Id = tt.Id, Name = UiLanguage.IsEnglish && tt.NameEn != null ? tt.NameEn : tt.Name })
                .OrderBy(o => o.Name).ToListAsync(ct),
            Departments = await _context.Departments.Where(d => d.IsActive)
                .Select(d => new TicketOption { Id = d.Id, Name = UiLanguage.IsEnglish && d.NameEn != null ? d.NameEn : d.Name })
                .OrderBy(o => o.Name).ToListAsync(ct)
        };
    }

    /// <summary>
    /// Branch-manager users keyed by the branch each manages (holders of ViewBranchHome with a ManagedBranchId) — the
    /// «المسؤول» of a ticket with no department. Moved here from TicketsController (unchanged) so the list and the
    /// controller share one lookup.
    /// </summary>
    public async Task<Dictionary<int, ApplicationUser>> ManagerByBranchIdAsync()
    {
        var branchManagers = await _permissions.UsersHoldingAsync(Policies.ViewBranchHome);
        return branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>The table part: tab counts (one grouped query), the page of rows, chips.</summary>
    public async Task<TicketResultsModel> ResultsAsync(TicketsFilter f, TicketQueryContext ctx, TicketFilterOptions options, CancellationToken ct = default)
    {
        var query = ApplyTable(ApplyPlace(Scoped(ctx), f), f);
        if (f.Mine)
        {
            var mine = await AwaitingMeIdsAsync(query, ctx, ct);
            query = query.Where(t => mine.Contains(t.Id));
        }

        var grouped = await query.GroupBy(t => t.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var tabCounts = new Dictionary<string, int> { [""] = grouped.Sum(g => g.Count) };
        foreach (var s in TicketsFilter.TabStatuses)
            tabCounts[s] = grouped.Where(g => g.Key.ToString() == s).Sum(g => g.Count);

        var filtered = ApplyStatus(query, f.Status);
        var total = f.Status switch
        {
            null => tabCounts[""],
            TicketsFilter.StatusActive => grouped.Where(g => g.Key != TicketStatus.Closed && g.Key != TicketStatus.Rejected).Sum(g => g.Count),
            TicketsFilter.StatusAwaitingClose => await filtered.CountAsync(ct),
            _ => tabCounts[f.Status]
        };
        var pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)TicketsFilter.PageSize));
        if (f.Page > pageCount)
            f.Page = pageCount;

        var asc = f.Dir == "asc";
        filtered = f.Sort switch
        {
            "id" => asc ? filtered.OrderBy(t => t.Id) : filtered.OrderByDescending(t => t.Id),
            "branch" => asc ? filtered.OrderBy(t => t.Branch.Name).ThenByDescending(t => t.Id) : filtered.OrderByDescending(t => t.Branch.Name).ThenByDescending(t => t.Id),
            // Severity is stored as a string — rank it explicitly.
            "severity" => asc
                ? filtered.OrderBy(t => t.Severity == SeverityLevel.High ? 3 : t.Severity == SeverityLevel.Medium ? 2 : 1).ThenByDescending(t => t.Id)
                : filtered.OrderByDescending(t => t.Severity == SeverityLevel.High ? 3 : t.Severity == SeverityLevel.Medium ? 2 : 1).ThenByDescending(t => t.Id),
            // remaining SLA = the due date; no due date always last
            "sla" => asc
                ? filtered.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenByDescending(t => t.Id)
                : filtered.OrderBy(t => t.DueDate == null).ThenByDescending(t => t.DueDate).ThenByDescending(t => t.Id),
            _ => filtered.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
        };

        var rows = await filtered
            .Skip((f.Page - 1) * TicketsFilter.PageSize)
            .Take(TicketsFilter.PageSize)
            .Select(t => new TicketRow
            {
                Id = t.Id,
                TicketTypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                Description = t.Description,
                CreatedAt = t.CreatedAt,
                DueDate = t.DueDate,
                ClosedAt = t.ClosedAt,
                BranchName = (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name),
                BranchCity = t.Branch.City,
                BranchId = t.BranchId,
                AssignedToDepartmentId = t.AssignedToDepartmentId,
                AssignedToDepartmentName = t.AssignedToDepartment != null ? (UiLanguage.IsEnglish && t.AssignedToDepartment.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment.Name) : null,
                WorkOrderId = _context.WorkOrders.Where(w => w.TicketId == t.Id).Select(w => (int?)w.Id).FirstOrDefault(),
                WorkOrderStage = _context.WorkOrders.Where(w => w.TicketId == t.Id).Select(w => (WorkOrderStage?)w.Stage).FirstOrDefault()
            })
            .ToListAsync(ct);

        var managerByBranchId = rows.Count == 0 ? new Dictionary<int, ApplicationUser>() : await ManagerByBranchIdAsync();
        foreach (var row in rows)
        {
            row.AssignedToName = managerByBranchId.TryGetValue(row.BranchId, out var manager) ? manager.FullName : null;
            SetActions(row, ctx);
        }

        return new TicketResultsModel
        {
            Filter = f,
            Options = options,
            Rows = rows,
            Total = total,
            PageCount = pageCount,
            TabCounts = tabCounts,
            Chips = Chips(f, options),
            CanValidate = ctx.CanValidate,
            Today = AppClock.Today
        };
    }

    private static List<TicketFilterChip> Chips(TicketsFilter f, TicketFilterOptions options)
    {
        var chips = new List<TicketFilterChip>();
        void Add(string label, Action<TicketsFilter> clear) => chips.Add(new TicketFilterChip { Label = label, Without = f.With(clear) });

        if (f.Status is { } status)
            Add(UiText.T("الحالة: {0}", StatusLabel(status)), x => x.Status = null);
        foreach (var s in f.Sev)
            Add(UiText.T("الخطورة: {0}", SeverityLabel(s)), x => x.Sev.Remove(s));
        if (f.City is { } city)
            Add(UiText.T("المدينة: {0}", city), x => x.City = null);
        if (f.Branch is { } branchId)
            Add(UiText.T("الفرع: {0}", options.Branches.FirstOrDefault(b => b.Id == branchId)?.Name ?? "#" + branchId), x => x.Branch = null);
        if (f.Type is { } typeId)
            Add(UiText.T("النوع: {0}", options.Types.FirstOrDefault(o => o.Id == typeId)?.Name ?? "#" + typeId), x => x.Type = null);
        if (f.Handler == TicketsFilter.HandlerBranchManager)
            Add(UiText.T("المسؤول: {0}", UiText.T("مدير الفرع")), x => x.Handler = null);
        else if (f.HandlerDepartmentId is { } departmentId)
            Add(UiText.T("المسؤول: {0}", options.Departments.FirstOrDefault(o => o.Id == departmentId)?.Name ?? "#" + departmentId), x => x.Handler = null);
        if (f.From is not null || f.To is not null)
            Add(UiText.T("التاريخ: {0} – {1}", f.From ?? "…", f.To ?? "…"), x => { x.From = null; x.To = null; });
        if (f.Overdue)
            Add(UiText.T("المتأخرة فقط"), x => x.Overdue = false);
        if (f.Mine)
            Add(UiText.T("بانتظار قراري"), x => x.Mine = false);
        if (f.Q is { } q)
            Add(UiText.T("بحث: {0}", q), x => x.Q = null);
        return chips;
    }

    public static string StatusLabel(string status) => status switch
    {
        "Open" => UiText.T("مفتوحة"),
        "InProgress" => UiText.T("قيد المعالجة"),
        "Resolved" => UiText.T("تم الحل"),
        "Reopened" => UiText.T("أعيد فتحها"),
        "Closed" => UiText.T("مغلقة"),
        TicketsFilter.StatusActive => UiText.T("المفتوحة فقط"),
        TicketsFilter.StatusAwaitingClose => UiText.T("بانتظار اعتماد الإغلاق"),
        _ => UiText.T("مرفوضة")
    };

    public static string SeverityLabel(string severity) => severity switch
    {
        "High" => UiText.T("عالية"),
        "Medium" => UiText.T("متوسطة"),
        _ => UiText.T("منخفضة")
    };
}
