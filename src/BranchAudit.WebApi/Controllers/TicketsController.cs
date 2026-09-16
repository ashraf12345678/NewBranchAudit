using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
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
/// Resource: Tickets. Replaces the ticket actions that used to be duplicated (near-identically)
/// across BranchManagerController (branch-scoped) and QualityManagerController (unscoped).
/// Authorization ("can this role view/close tickets") is expressed with named policies
/// (Authorization/Policies.cs); Data Scope ("which branch's tickets") comes from
/// IBranchAccessService, not from role-specific code paths.
/// </summary>
[Authorize(Policy = Policies.ViewTickets)]
public class TicketsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IBranchAccessService _branchAccess;
    private readonly IFileStorageService _fileStorage;

    public TicketsController(
        IApplicationDbContext context,
        UserManager<ApplicationUser> userManager,
        IBranchAccessService branchAccess,
        IFileStorageService fileStorage)
    {
        _context = context;
        _userManager = userManager;
        _branchAccess = branchAccess;
        _fileStorage = fileStorage;
    }

    /// <summary>
    /// Every ticket the caller's data scope allows: a BranchManager sees their one branch's
    /// tickets (as BranchManagerController.Tickets did), a QualityManager sees every branch's
    /// (as QualityManagerController.Tickets did). The view decides whether to render the
    /// branch column / resolve / validate actions based on role, same as before.
    ///
    /// 2026-09-16: optional <paramref name="severity"/> / <paramref name="openOnly"/> query-string
    /// filters, so the Home dashboard's "تذاكر عالية الخطورة" and "التذاكر المفتوحة" stat boxes can
    /// deep-link to just the tickets they're counting instead of the full unfiltered list (flagged
    /// as a gap in the 2026-09-15 clickable-stat-boxes work). <paramref name="openOnly"/> uses the
    /// same "still open" definition as every open-ticket count elsewhere in this controller/
    /// DashboardController (Status != Closed && Status != Rejected — i.e. also covers InProgress/
    /// Resolved/Reopened, not just the literal "Open" status), so the list a box links to always
    /// matches the number printed on that box.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(SeverityLevel? severity, bool openOnly = false)
    {
        var accessibleBranchIds = await _branchAccess.GetAccessibleBranchIdsAsync();

        var query = _context.Tickets
            .Include(t => t.TicketType)
            .Include(t => t.Branch)
            .AsQueryable();

        if (accessibleBranchIds is not null)
            query = query.Where(t => accessibleBranchIds.Contains(t.BranchId));

        if (severity.HasValue)
            query = query.Where(t => t.Severity == severity.Value);

        if (openOnly)
            query = query.Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);

        var tickets = await query
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TicketRow
            {
                Id = t.Id,
                TicketTypeName = t.TicketType.Name,
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                Description = t.Description,
                CreatedAt = t.CreatedAt,
                BranchName = t.Branch.Name,
                BranchId = t.BranchId
            })
            .ToListAsync();

        var managerByBranchId = await GetManagerByBranchIdAsync();
        foreach (var ticket in tickets)
            ticket.AssignedToName = managerByBranchId.TryGetValue(ticket.BranchId, out var manager) ? manager.FullName : null;

        return View(new TicketsViewModel
        {
            Tickets = tickets,
            FilterSeverity = severity,
            FilterOpenOnly = openOnly
        });
    }

    /// <summary>
    /// Reached by clicking through the Dashboard's branch table: current open tickets for one
    /// branch (was QualityManagerController.BranchTickets). Scoped through the same
    /// IBranchAccessService as everything else here, so a BranchManager could reach their own
    /// branch through this route too, not just QualityManager.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Branch(int branchId)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId))
            return NotFound();

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId);
        if (branch is null)
            return NotFound();

        var tickets = await _context.Tickets
            .Include(t => t.TicketType)
            .Where(t => t.BranchId == branchId && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TicketRow
            {
                Id = t.Id,
                TicketTypeName = t.TicketType.Name,
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                Description = t.Description,
                CreatedAt = t.CreatedAt,
                BranchId = t.BranchId
            })
            .ToListAsync();

        var managerByBranchId = await GetManagerByBranchIdAsync();
        var assignedToName = managerByBranchId.TryGetValue(branchId, out var manager) ? manager.FullName : null;
        foreach (var ticket in tickets)
            ticket.AssignedToName = assignedToName;

        return View(new BranchTicketsViewModel
        {
            BranchId = branch.Id,
            BranchName = branch.Name,
            Tickets = tickets
        });
    }

    /// <summary>Ticket details + status log. Was duplicated on both former role controllers.</summary>
    [HttpGet]
    public async Task<IActionResult> Details(int ticketId)
    {
        var ticket = await _context.Tickets
            .Include(t => t.TicketType)
            .Include(t => t.Branch)
            .Include(t => t.StatusLogs)
            .Include(t => t.Attachments)
            .FirstOrDefaultAsync(t => t.Id == ticketId);

        if (ticket is null || !await _branchAccess.CanAccessBranchAsync(ticket.BranchId))
            return NotFound();

        var vm = await BuildTicketDetailsViewModelAsync(ticket);
        return View(vm);
    }

    /// <summary>
    /// Manual ticket creation for the caller's own branch (2026-09-15, "إنشاء قضية جديدة" quick
    /// action on Dashboard/BranchHome). BranchManager only (Policies.CreateTickets) — whether a
    /// Supervisor should also get an entry point for this is still an open question from
    /// `ticket-workflow-assignment-resolution-closure-rules.md`. Ticket already had
    /// CreatedManually/TicketTypeId/Severity/Description; this is simply the first UI path that
    /// actually sets CreatedManually = true instead of leaving every ticket auto-generated.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.CreateTickets)]
    public async Task<IActionResult> Create()
    {
        var branchId = await GetOwnBranchIdAsync();
        if (branchId is null)
        {
            TempData["ToastError"] = "لا يوجد فرع مرتبط بحسابك بعد — تواصل مع مدير الجودة.";
            return RedirectToAction(nameof(Index));
        }

        return View(await BuildTicketCreateViewModelAsync());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.CreateTickets)]
    public async Task<IActionResult> Create(int ticketTypeId, SeverityLevel severity, string? description)
    {
        var branchId = await GetOwnBranchIdAsync();
        if (branchId is null)
        {
            TempData["ToastError"] = "لا يوجد فرع مرتبط بحسابك بعد — تواصل مع مدير الجودة.";
            return RedirectToAction(nameof(Index));
        }

        var ticketType = await _context.TicketTypes.FirstOrDefaultAsync(tt => tt.Id == ticketTypeId && tt.IsActive);
        if (ticketType is null)
        {
            var vm = await BuildTicketCreateViewModelAsync();
            vm.ErrorMessage = "لازم تختار نوع قضية صحيح.";
            return View(vm);
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            var vm = await BuildTicketCreateViewModelAsync();
            vm.ErrorMessage = "لازم تكتب وصف للقضية.";
            return View(vm);
        }

        var createdById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

        var ticket = new Ticket
        {
            BranchId = branchId.Value,
            TicketTypeId = ticketType.Id,
            Severity = severity,
            Description = description.Trim(),
            Status = TicketStatus.Open,
            CreatedManually = true,
            CreatedById = createdById
        };
        _context.Tickets.Add(ticket);

        // بنربط الـ log بالـ navigation property (Ticket = ticket) مش TicketId مباشرة، عشان EF
        // Core يظبط الـ FK لوحده بعد ما يتحفظ الـ ticket الجديد — كله في نفس SaveChangesAsync.
        _context.TicketStatusLogs.Add(new TicketStatusLog
        {
            Ticket = ticket,
            Status = TicketStatus.Open,
            ChangedById = createdById,
            ChangedAt = DateTime.UtcNow
        });

        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = "تم إنشاء القضية بنجاح.";
        return RedirectToAction(nameof(Details), new { ticketId = ticket.Id });
    }

    /// <summary>
    /// Handler action (was BranchManagerController.CloseTicket, then TicketsController.Close
    /// before 2026-09-15's resolve/validate split). A BranchManager can no longer close a ticket
    /// directly — this only moves it to "Resolved" and hands it to QualityManager, who alone can
    /// Approve (→ Closed) or Reopen it (see below). Still reached through the "حل التذكرة" popup
    /// (Views/Tickets/_CloseTicketModal.cshtml, Index.cshtml and Details.cshtml), which still
    /// requires a resolution description and at least one evidence photo — both enforced here
    /// server-side, because a resolution with no explanation or evidence isn't useful to whoever
    /// validates it later.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ResolveTickets)]
    public async Task<IActionResult> Resolve(int ticketId, string? resolutionNotes, List<IFormFile>? evidenceImages)
    {
        var redirectBack = RedirectBackOr(nameof(Index));

        var ticket = await _context.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId);
        if (ticket is null || !await _branchAccess.CanAccessBranchAsync(ticket.BranchId))
            return redirectBack;

        if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
        {
            TempData["ToastError"] = "التذكرة اتحلت أو اتقفلت بالفعل.";
            return redirectBack;
        }

        if (string.IsNullOrWhiteSpace(resolutionNotes))
        {
            TempData["ToastError"] = "لازم تكتب وصف لطريقة حل المشكلة قبل تسجيل الحل.";
            return redirectBack;
        }

        var images = (evidenceImages ?? new List<IFormFile>()).Where(f => f.Length > 0).ToList();
        if (images.Count == 0)
        {
            TempData["ToastError"] = "لازم ترفع صورة واحدة على الأقل توثّق الحل قبل تسجيل الحل.";
            return redirectBack;
        }

        if (images.Any(f => !f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
        {
            TempData["ToastError"] = "الملفات المرفقة لازم تكون صور فقط.";
            return redirectBack;
        }

        var resolvedById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        foreach (var image in images)
        {
            await using var stream = image.OpenReadStream();
            var url = await _fileStorage.SaveAsync(stream, image.FileName, image.ContentType, HttpContext.RequestAborted);
            ticket.Attachments.Add(new TicketAttachment { FileUrl = url });
        }

        ticket.ResolutionNotes = resolutionNotes.Trim();
        ticket.Status = TicketStatus.Resolved;

        _context.TicketStatusLogs.Add(new TicketStatusLog
        {
            TicketId = ticket.Id,
            Status = TicketStatus.Resolved,
            ChangedById = resolvedById,
            ChangedAt = DateTime.UtcNow,
            Notes = ticket.ResolutionNotes
        });

        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = "تم تسجيل حل التذكرة، وبانتظار اعتماد مدير الجودة.";
        return redirectBack;
    }

    /// <summary>
    /// Validator action (QualityManager only): approves a Resolved ticket's fix and closes it for
    /// good. Can only be reached from "Resolved" — a ticket can't be closed unless the Handler
    /// resolved it first (ticket-workflow rule, 2026-09-15).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ValidateTickets)]
    public async Task<IActionResult> Approve(int ticketId)
    {
        var redirectBack = RedirectBackOr(nameof(Index));

        var ticket = await _context.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId);
        if (ticket is null || !await _branchAccess.CanAccessBranchAsync(ticket.BranchId))
            return redirectBack;

        if (ticket.Status != TicketStatus.Resolved)
        {
            TempData["ToastError"] = "التذكرة لازم تكون بحالة \"تم الحل\" قبل اعتماد إغلاقها.";
            return redirectBack;
        }

        var closedById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        ticket.Status = TicketStatus.Closed;
        ticket.ClosedAt = DateTime.UtcNow;
        ticket.ClosedById = closedById;

        _context.TicketStatusLogs.Add(new TicketStatusLog
        {
            TicketId = ticket.Id,
            Status = TicketStatus.Closed,
            ChangedById = closedById,
            ChangedAt = DateTime.UtcNow
        });

        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = "تم اعتماد الحل وقفل التذكرة.";
        return redirectBack;
    }

    /// <summary>
    /// Validator action (QualityManager only): rejects a Resolved ticket's fix and reopens it for
    /// the Handler to try again, with a mandatory reason so the Handler knows what was wrong.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ValidateTickets)]
    public async Task<IActionResult> Reopen(int ticketId, string? rejectionReason)
    {
        var redirectBack = RedirectBackOr(nameof(Index));

        var ticket = await _context.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId);
        if (ticket is null || !await _branchAccess.CanAccessBranchAsync(ticket.BranchId))
            return redirectBack;

        if (ticket.Status != TicketStatus.Resolved)
        {
            TempData["ToastError"] = "التذكرة لازم تكون بحالة \"تم الحل\" قبل رفض حلها وإعادة فتحها.";
            return redirectBack;
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            TempData["ToastError"] = "لازم تكتب سبب رفض الحل قبل إعادة فتح التذكرة.";
            return redirectBack;
        }

        var changedById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        ticket.Status = TicketStatus.Reopened;

        _context.TicketStatusLogs.Add(new TicketStatusLog
        {
            TicketId = ticket.Id,
            Status = TicketStatus.Reopened,
            ChangedById = changedById,
            ChangedAt = DateTime.UtcNow,
            Notes = rejectionReason.Trim()
        });

        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = "تم رفض الحل وإعادة فتح التذكرة.";
        return redirectBack;
    }

    /// <summary>
    /// Sends the user back to whichever ticket view (Index/Branch/Details) the popup was opened
    /// from, so acting from a ticket's Details page doesn't dump them back on the list. Falls
    /// back to the given action if there's no usable Referer (e.g. a direct POST).
    /// </summary>
    private IActionResult RedirectBackOr(string fallbackAction)
    {
        var referer = Request.Headers.Referer.ToString();
        return string.IsNullOrWhiteSpace(referer) ? RedirectToAction(fallbackAction) : Redirect(referer);
    }

    /// <summary>The current user's own ManagedBranchId, or null if they're not a BranchManager
    /// with a branch assigned yet. Used by Create (GET/POST) — a BranchManager only ever files a
    /// manual ticket against their own branch, no branch picker needed.</summary>
    private async Task<int?> GetOwnBranchIdAsync()
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (userId is null)
            return null;

        var user = await _userManager.FindByIdAsync(userId);
        return user?.ManagedBranchId;
    }

    private async Task<TicketCreateViewModel> BuildTicketCreateViewModelAsync()
    {
        var ticketTypes = await _context.TicketTypes
            .Where(tt => tt.IsActive)
            .OrderBy(tt => tt.Name)
            .Select(tt => new TicketTypeOption { Id = tt.Id, Name = tt.Name })
            .ToListAsync();

        return new TicketCreateViewModel { TicketTypes = ticketTypes };
    }

    /// <summary>
    /// BranchManager-role users keyed by the single branch each manages (ApplicationUser.
    /// ManagedBranchId) — the ticket's "Assigned To" per the ticket-workflow rules (2026-09-15),
    /// since every ticket source currently hands off to the branch's Branch Manager. Shared by
    /// Index/Branch/Details so there's one lookup, not three.
    /// </summary>
    private async Task<Dictionary<int, ApplicationUser>> GetManagerByBranchIdAsync()
    {
        var branchManagers = await _userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager));
        return branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
    }

    private async Task<TicketDetailsViewModel> BuildTicketDetailsViewModelAsync(Ticket ticket)
    {
        // اجمع كل الـ user ids اللي محتاجين نعرض اسمهم (منشئ التذكرة + كل صاحب سطر في السجل) بضربة واحدة
        var userIds = new List<string?> { ticket.CreatedById, ticket.ClosedById }
            .Concat(ticket.StatusLogs.Select(l => l.ChangedById))
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct()
            .ToList();

        var nameById = new Dictionary<string, string>();
        foreach (var id in userIds)
        {
            var user = await _userManager.FindByIdAsync(id!);
            if (user is not null)
                nameById[id!] = user.FullName;
        }

        string? NameOf(string? id) => id is not null && nameById.TryGetValue(id, out var name) ? name : null;

        var managerByBranchId = await GetManagerByBranchIdAsync();
        managerByBranchId.TryGetValue(ticket.BranchId, out var assignedManager);

        return new TicketDetailsViewModel
        {
            Id = ticket.Id,
            BranchName = ticket.Branch.Name,
            TicketTypeName = ticket.TicketType.Name,
            Severity = ticket.Severity.ToString(),
            Status = ticket.Status.ToString(),
            Description = ticket.Description,
            CreatedManually = ticket.CreatedManually,
            CreatedByName = NameOf(ticket.CreatedById) ?? "غير معروف",
            CreatedAt = ticket.CreatedAt,
            AssignedToName = assignedManager?.FullName,
            AssignedToEmail = assignedManager?.Email,
            ResolutionNotes = ticket.ResolutionNotes,
            ClosedAt = ticket.ClosedAt,
            ClosedByName = NameOf(ticket.ClosedById),
            AttachmentUrls = ticket.Attachments.Select(a => a.FileUrl).ToList(),
            StatusLogs = ticket.StatusLogs
                .OrderBy(l => l.ChangedAt)
                .Select(l => new TicketStatusLogRow
                {
                    Status = l.Status.ToString(),
                    ChangedAt = l.ChangedAt,
                    ChangedByName = NameOf(l.ChangedById) ?? "النظام",
                    Notes = l.Notes
                })
                .ToList()
        };
    }
}
