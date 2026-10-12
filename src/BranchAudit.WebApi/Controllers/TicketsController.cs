using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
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
///
/// 2026-09-16: optional department (team) routing added — see Ticket.AssignedToDepartmentId,
/// Department.cs and DepartmentsController. A ticket with a department assigned can only be
/// resolved by that department's manager (ApplicationUser.ManagedDepartmentId), not by the
/// branch's own manager; see CanResolveTicket, used consistently by Index/Details (to decide
/// whether to show the "حل التذكرة" button) and Resolve (to actually enforce it server-side).
/// </summary>
[Authorize(Policy = Policies.ViewTickets)]
public class TicketsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IBranchAccessService _branchAccess;
    private readonly IFileStorageService _fileStorage;
    private readonly INotificationService _notifications;
    private readonly IWorkOrderService _workOrders;
    private readonly IAuthorizationService _authorization;
    private readonly IPermissionService _permissions;
    private readonly IOrgScopeService _scope;
    private readonly IHierarchyResolver _hierarchy;

    public TicketsController(
        IApplicationDbContext context,
        UserManager<ApplicationUser> userManager,
        IBranchAccessService branchAccess,
        IFileStorageService fileStorage,
        INotificationService notifications,
        IWorkOrderService workOrders,
        IAuthorizationService authorization,
        IPermissionService permissions,
        IOrgScopeService scope,
        IHierarchyResolver hierarchy)
    {
        _context = context;
        _userManager = userManager;
        _branchAccess = branchAccess;
        _fileStorage = fileStorage;
        _notifications = notifications;
        _workOrders = workOrders;
        _authorization = authorization;
        _permissions = permissions;
        _scope = scope;
        _hierarchy = hierarchy;
    }

    /// <summary>
    /// Every ticket the caller's data scope allows: a BranchManager sees their one branch's
    /// tickets (as BranchManagerController.Tickets did), a QualityManager sees every branch's
    /// (as QualityManagerController.Tickets did). The view decides whether to render the
    /// branch column / resolve / validate actions based on role, same as before.
    ///
    /// 2026-09-16: also includes any ticket routed to a department the caller manages, even on a
    /// branch outside their normal branch scope (e.g. a Supervisor who manages the "الصيانة"
    /// department needs to see Maintenance-routed tickets on branches they don't personally
    /// supervise) — see Ticket.AssignedToDepartmentId.
    ///
    /// Optional <paramref name="severity"/> / <paramref name="openOnly"/> query-string filters
    /// (also 2026-09-16), so the Home dashboard's "تذاكر عالية الخطورة" and "التذاكر المفتوحة" stat
    /// boxes can deep-link to just the tickets they're counting instead of the full unfiltered
    /// list (flagged as a gap in the 2026-09-15 clickable-stat-boxes work). <paramref
    /// name="openOnly"/> uses the same "still open" definition as every open-ticket count
    /// elsewhere in this controller/DashboardController (Status != Closed && Status != Rejected
    /// — i.e. also covers InProgress/Resolved/Reopened, not just the literal "Open" status), so
    /// the list a box links to always matches the number printed on that box.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(SeverityLevel? severity, bool openOnly = false)
    {
        // 2026-10-10 (positions plan, phase 4): the ViewTickets SCOPE — All, or the user's «فروعه» branches, or
        // tickets routed to their department, or tickets created by someone the scope covers — plus, as before, the
        // tickets routed to the department they manage (they are its handler).
        var spec = await _scope.ScopeAsync(User, Policies.ViewTickets);
        var currentUser = await GetCurrentUserAsync();
        var managedDepartmentId = currentUser?.ManagedDepartmentId;

        var query = _context.Tickets
            .Include(t => t.TicketType)
            .Include(t => t.Branch)
            .Include(t => t.AssignedToDepartment)
            .AsQueryable();

        if (!spec.IsAll)
        {
            var branchIds = spec.BranchIds;
            var userIds = spec.UserIds;
            var scopeDepartmentId = spec.DepartmentId;
            query = query.Where(t => branchIds.Contains(t.BranchId)
                || (managedDepartmentId.HasValue && t.AssignedToDepartmentId == managedDepartmentId)
                || (scopeDepartmentId.HasValue && t.AssignedToDepartmentId == scopeDepartmentId)
                || (t.CreatedById != null && userIds.Contains(t.CreatedById)));
        }

        if (severity.HasValue)
            query = query.Where(t => t.Severity == severity.Value);

        if (openOnly)
            query = query.Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);

        var tickets = await query
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TicketRow
            {
                Id = t.Id,
                TicketTypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                Description = t.Description,
                CreatedAt = t.CreatedAt,
                DueDate = t.DueDate,
                BranchName = (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name),
                BranchId = t.BranchId,
                AssignedToDepartmentId = t.AssignedToDepartmentId,
                AssignedToDepartmentName = t.AssignedToDepartment != null ? (UiLanguage.IsEnglish && t.AssignedToDepartment.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment.Name) : null
            })
            .ToListAsync();

        var managerByBranchId = await GetManagerByBranchIdAsync();
        // 2026-10-10 (phase 5): the «فروعه» branches the caller resolves tickets for.
        var resolveBranchIds = currentUser is null ? new HashSet<int>() : await _hierarchy.ActorBranchIdsAsync(currentUser, Policies.ResolveTickets);
        var confirmBranchIds = currentUser is null ? new HashSet<int>() : await _hierarchy.ActorBranchIdsAsync(currentUser, Policies.ConfirmMaintenanceWork);
        // 2026-10-06: tickets with a work order leave the «حل التذكرة» flow (maintenance module).
        var departmentTicketIds = tickets.Where(t => t.AssignedToDepartmentId.HasValue).Select(t => t.Id).ToList();
        // 2026-10-06 (phase 2): + the stage, so lists can tell «بانتظار تأكيد الفرع» (7) from «بانتظار الإغلاق» (8)
        // without a new TicketStatus value.
        var workOrderByTicketId = departmentTicketIds.Count == 0
            ? new Dictionary<int, (int Id, WorkOrderStage Stage)>()
            : (await _context.WorkOrders.Where(w => departmentTicketIds.Contains(w.TicketId))
                    .Select(w => new { w.TicketId, w.Id, w.Stage }).ToListAsync())
                .ToDictionary(w => w.TicketId, w => (w.Id, w.Stage));
        foreach (var ticket in tickets)
        {
            ticket.AssignedToName = managerByBranchId.TryGetValue(ticket.BranchId, out var manager) ? manager.FullName : null;
            if (workOrderByTicketId.TryGetValue(ticket.Id, out var wo))
            {
                ticket.WorkOrderId = wo.Id;
                ticket.WorkOrderStage = wo.Stage;
            }
            ticket.CanResolve = ticket.WorkOrderId is null
                && CanResolveTicket(ticket.AssignedToDepartmentId, ticket.Status, resolveBranchIds.Contains(ticket.BranchId), managedDepartmentId);
            ticket.CanConfirmMaintenance = ticket.WorkOrderStage == WorkOrderStage.BranchConfirmation && confirmBranchIds.Contains(ticket.BranchId);
        }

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
    /// branch through this route too, not just QualityManager. Read-only (no resolve/validate
    /// actions on this view), so it doesn't need CanResolve — department name is still shown for
    /// context though.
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
            .Include(t => t.AssignedToDepartment)
            .Where(t => t.BranchId == branchId && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TicketRow
            {
                Id = t.Id,
                TicketTypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                Description = t.Description,
                CreatedAt = t.CreatedAt,
                DueDate = t.DueDate,
                BranchId = t.BranchId,
                AssignedToDepartmentId = t.AssignedToDepartmentId,
                AssignedToDepartmentName = t.AssignedToDepartment != null ? (UiLanguage.IsEnglish && t.AssignedToDepartment.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment.Name) : null
            })
            .ToListAsync();

        var managerByBranchId = await GetManagerByBranchIdAsync();
        var assignedToName = managerByBranchId.TryGetValue(branchId, out var manager) ? manager.FullName : null;
        // 2026-10-06 (maintenance phase 2): work-order stage for the «بانتظار تأكيد الفرع / الإغلاق» chip.
        var ticketIds = tickets.Select(t => t.Id).ToList();
        var stages = await _context.WorkOrders.Where(w => ticketIds.Contains(w.TicketId))
            .Select(w => new { w.TicketId, w.Id, w.Stage }).ToListAsync();
        foreach (var ticket in tickets)
        {
            ticket.AssignedToName = assignedToName;
            var wo = stages.FirstOrDefault(s => s.TicketId == ticket.Id);
            ticket.WorkOrderId = wo?.Id;
            ticket.WorkOrderStage = wo?.Stage;
        }

        return View(new BranchTicketsViewModel
        {
            BranchId = branch.Id,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            Tickets = tickets
        });
    }

    /// <summary>
    /// Ticket details + status log. Was duplicated on both former role controllers.
    ///
    /// 2026-09-16: access is granted either the original way (the caller's branch scope covers
    /// this ticket's branch) or, new, when the ticket is routed to a department the caller
    /// manages — same widened visibility as Index above, needed so a department manager can open
    /// a ticket's details even for a branch outside their normal scope.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Details(int ticketId)
    {
        var ticket = await _context.Tickets
            .Include(t => t.TicketType)
            .Include(t => t.Branch)
            .Include(t => t.StatusLogs)
            .Include(t => t.Attachments)
            .Include(t => t.AssignedToDepartment)
            .FirstOrDefaultAsync(t => t.Id == ticketId);

        if (ticket is null)
            return NotFound();

        var currentUser = await GetCurrentUserAsync();
        var canAccessByDepartment = ticket.AssignedToDepartmentId.HasValue
            && currentUser?.ManagedDepartmentId == ticket.AssignedToDepartmentId;

        // 2026-10-10 (positions plan, phase 4): the ViewTickets scope (branches, department, own).
        if (!canAccessByDepartment && !TicketVisible(await _scope.ScopeAsync(User, Policies.ViewTickets), ticket.BranchId, ticket.AssignedToDepartmentId, ticket.CreatedById))
            return NotFound();

        var vm = await BuildTicketDetailsViewModelAsync(ticket, currentUser);
        return View(vm);
    }

    /// <summary>
    /// Manual ticket creation for the caller's own branch (2026-09-15, "إنشاء تذكرة جديدة" quick
    /// action on Dashboard/BranchHome). BranchManager only (Policies.CreateTickets) — whether a
    /// Supervisor should also get an entry point for this is still an open question from
    /// `ticket-workflow-assignment-resolution-closure-rules.md`. Ticket already had
    /// CreatedManually/TicketTypeId/Severity/Description; this is simply the first UI path that
    /// actually sets CreatedManually = true instead of leaving every ticket auto-generated.
    ///
    /// 2026-09-16: the form gained an optional department picker and optional evidence photos —
    /// see the POST overload below.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.CreateTickets)]
    public async Task<IActionResult> Create(int? branchId = null)
    {
        // 2026-10-07: QualityManager / OperationsManager pick the branch on the form — no own branch needed.
        if (!await PicksBranchAsync() && await GetOwnBranchIdAsync() is null)
        {
            TempData["ToastError"] = UiText.T("لا يوجد فرع مرتبط بحسابك بعد — تواصل مع مسؤول النظام.");
            return RedirectToAction(nameof(Index));
        }

        // 2026-10-08: ?branchId= preselects the «الفرع» picker («فتح تذكرة» on Dashboard/Branch). Only for roles that
        // pick a branch; the POST still re-checks the branch. A BranchManager's own branch is never overridden.
        return View(await BuildTicketCreateViewModelAsync(await PicksBranchAsync() ? branchId : null));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.CreateTickets)]
    public async Task<IActionResult> Create(
        int ticketTypeId,
        SeverityLevel severity,
        string? description,
        int? departmentId,
        DateTime? dueDate,
        List<IFormFile>? evidenceImages,
        int? branchId = null)
    {
        // 2026-10-08: a validation error re-renders the form with the posted type + department kept as they
        // were (the maintenance auto-fill script leaves a posted form alone).
        async Task<IActionResult> RedisplayAsync(string error)
        {
            var vm = await BuildTicketCreateViewModelAsync(branchId);
            vm.ErrorMessage = error;
            vm.Posted = true;
            vm.SelectedTicketTypeId = ticketTypeId > 0 ? ticketTypeId : null;
            vm.SelectedDepartmentId = departmentId;
            return View(vm);
        }

        // 2026-10-07: BranchManager → always its own branch (a posted branchId is ignored). QualityManager /
        // OperationsManager → the required «الفرع» picker, re-checked against the active branches here.
        int ticketBranchId;
        if (await PicksBranchAsync())
        {
            if (branchId is null || !await _context.Branches.AnyAsync(b => b.Id == branchId && b.IsActive))
            {
                return await RedisplayAsync(UiText.T("لازم تختار فرع نشط للتذكرة."));
            }
            ticketBranchId = branchId.Value;
        }
        else
        {
            var ownBranchId = await GetOwnBranchIdAsync();
            if (ownBranchId is null)
            {
                TempData["ToastError"] = UiText.T("لا يوجد فرع مرتبط بحسابك بعد — تواصل مع مسؤول النظام.");
                return RedirectToAction(nameof(Index));
            }
            ticketBranchId = ownBranchId.Value;
        }

        var ticketType = await _context.TicketTypes.FirstOrDefaultAsync(tt => tt.Id == ticketTypeId && tt.IsActive);
        if (ticketType is null)
        {
            return await RedisplayAsync(UiText.T("لازم تختار نوع تذكرة صحيح."));
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            return await RedisplayAsync(UiText.T("لازم تكتب وصف للتذكرة."));
        }

        // القسم اختياري — لو اتحدد، لازم يكون قسم موجود ونشط فعلاً (مش مجرد رقم جاي من الفورم).
        // 2026-10-08: بيتحفظ اللي اتبعت بالظبط — حتى لو النوع «نوع صيانة» والمستخدم اختار قسم تاني أو «بدون»
        // (الاختيار التلقائي لقسم الصيانة في الفورم بس، مش هنا).
        Department? department = null;
        if (departmentId.HasValue)
        {
            department = await _context.Departments.FirstOrDefaultAsync(d => d.Id == departmentId.Value && d.IsActive);
            if (department is null)
            {
                return await RedisplayAsync(UiText.T("القسم المحدد غير صالح."));
            }
        }

        // صور توثيق اختيارية عند الإنشاء — على عكس صور "حل التذكرة" (Resolve) اللي إلزامية، هنا
        // التذكرة ممكن تتسجل من غير صور من الأساس وتتوثق لاحقًا وقت الحل
        var images = (evidenceImages ?? new List<IFormFile>()).Where(f => f.Length > 0).ToList();
        if (images.Any(f => !f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
        {
            return await RedisplayAsync(UiText.T("الملفات المرفقة لازم تكون صور فقط."));
        }

        var createdById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

        var ticket = new Ticket
        {
            BranchId = ticketBranchId,
            TicketTypeId = ticketType.Id,
            Severity = severity,
            Description = description.Trim(),
            Status = TicketStatus.Open,
            CreatedManually = true,
            CreatedById = createdById,
            AssignedToDepartmentId = department?.Id,
            DueDate = dueDate?.Date
        };
        _context.Tickets.Add(ticket);

        // 2026-10-06 (maintenance phase 1): routed to a maintenance department (Department.IsMaintenance)
        // → a stage-1 work order is added in this same SaveChangesAsync. Any other department or no
        // department: nothing happens here, the ticket behaves exactly as before.
        await _workOrders.AttachIfMaintenanceAsync(ticket, department, createdById, User);

        foreach (var image in images)
        {
            await using var stream = image.OpenReadStream();
            var url = await _fileStorage.SaveAsync(stream, image.FileName, image.ContentType, HttpContext.RequestAborted);
            ticket.Attachments.Add(new TicketAttachment { FileUrl = url, Purpose = AttachmentPurpose.Creation });
        }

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

        // 2026-09-26: notify the ticket's Handler — the department's manager when routed to a
        // department, otherwise this branch's manager (i.e. the creator, who is excluded).
        await _notifications.NotifyTicketAssignedAsync(new[] { ticket.Id }, excludeUserId: createdById);

        // 2026-10-07: opened by someone else (QualityManager / OperationsManager) AND routed to a department →
        // the branch's manager is not the Handler, so it wasn't told above; tell it through the same service.
        // (Not routed → it IS the Handler and was already notified.) Stored text → Arabic.
        if (department is not null && await PicksBranchAsync())
        {
            var creatorName = (await GetCurrentUserAsync())?.FullName ?? "مدير";
            // 2026-10-10 (positions plan, phase 5): every ViewTickets holder whose «فروعه» contains the branch.
            var branchManagerIds = (await _hierarchy.BranchActorsAsync(ticket.BranchId, Policies.ViewTickets)).Select(u => u.Id)
                .Where(id => id != createdById).ToList();
            if (branchManagerIds.Count > 0)
            {
                var text = (ticket.Description ?? string.Empty).Trim();
                var message = $"{creatorName} فتح تذكرة جديدة #{ticket.Id} على فرعك (محوّلة لقسم {department.Name}): "
                    + (text.Length > 150 ? text[..147] + "..." : text);
                await _notifications.NotifyManyAsync(
                    branchManagerIds.Select(id => (id, message, ticket.Id)).ToList(), NotificationEntityType.Ticket);
            }
        }

        TempData["ToastSuccess"] = UiText.T("تم إنشاء التذكرة بنجاح.");
        return RedirectToAction(nameof(Details), new { ticketId = ticket.Id });
    }

    /// <summary>
    /// Handler action (was BranchManagerController.CloseTicket, then TicketsController.Close
    /// before 2026-09-15's resolve/validate split). The Handler can no longer close a ticket
    /// directly — this only moves it to "Resolved" and hands it to QualityManager, who alone can
    /// Approve (→ Closed) or Reopen it (see below). Still reached through the "حل التذكرة" popup
    /// (Views/Tickets/_CloseTicketModal.cshtml, Index.cshtml and Details.cshtml), which still
    /// requires a resolution description and at least one evidence photo — both enforced here
    /// server-side, because a resolution with no explanation or evidence isn't useful to whoever
    /// validates it later.
    ///
    /// 2026-09-16: [Authorize(Policy = ResolveTickets)] now only confirms the caller has one of
    /// the three real roles (see Policies.ResolveTickets' doc comment) — the actual "is this
    /// person the Handler for THIS ticket" check happens here, and mirrors CanResolveTicket
    /// exactly (used by Index/Details to decide whether to show the button in the first place):
    /// a ticket with a department assigned may only be resolved by that department's manager; a
    /// ticket with no department keeps the original rule — must be a BranchManager with access to
    /// the ticket's branch.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ResolveTickets)]
    public async Task<IActionResult> Resolve(
        int ticketId,
        string? resolutionNotes,
        List<IFormFile>? evidenceImages,
        bool requiredInvoice,
        List<decimal?>? invoiceAmounts,
        List<IFormFile>? invoiceImages)
    {
        var redirectBack = RedirectBackOr(nameof(Index));

        var ticket = await _context.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId);
        if (ticket is null)
            return redirectBack;

        var currentUser = await GetCurrentUserAsync();
        // 2026-10-10 (positions plan, phase 5): a branch ticket → any ResolveTickets holder whose «فروعه» contains it.
        var isAllowed = ticket.AssignedToDepartmentId.HasValue
            ? currentUser?.ManagedDepartmentId == ticket.AssignedToDepartmentId
            : currentUser is not null && (await _hierarchy.ActorBranchIdsAsync(currentUser, Policies.ResolveTickets)).Contains(ticket.BranchId);

        if (!isAllowed)
            return Forbid();

        // 2026-10-06 (maintenance phase 1): a ticket with a work order is closed through the work
        // order's stages, never through «حل التذكرة» — blocked server-side, not only hidden.
        if (await _context.WorkOrders.AnyAsync(w => w.TicketId == ticket.Id))
        {
            TempData["ToastError"] = UiText.T("التذكرة دي ليها أمر عمل صيانة — بتتقفل من خلال مراحل أمر العمل، مش من «حل التذكرة».");
            return redirectBack;
        }

        if (ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
        {
            TempData["ToastError"] = UiText.T("التذكرة اتحلت أو اتقفلت بالفعل.");
            return redirectBack;
        }

        if (string.IsNullOrWhiteSpace(resolutionNotes))
        {
            TempData["ToastError"] = UiText.T("لازم تكتب وصف لطريقة حل المشكلة قبل تسجيل الحل.");
            return redirectBack;
        }

        var images = (evidenceImages ?? new List<IFormFile>()).Where(f => f.Length > 0).ToList();
        if (images.Count == 0)
        {
            TempData["ToastError"] = UiText.T("لازم ترفع صورة واحدة على الأقل توثّق الحل قبل تسجيل الحل.");
            return redirectBack;
        }

        if (images.Any(f => !f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
        {
            TempData["ToastError"] = UiText.T("الملفات المرفقة لازم تكون صور فقط.");
            return redirectBack;
        }

        // 2026-09-19: فواتير — الفورم فيه 3 خانات ثابتة (مبلغ + صورة)، كل خانة لازم تتملى كاملة
        // (الاتنين مع بعض) أو تفضل فاضية بالكامل؛ صف نص متعمّر (مبلغ من غير صورة أو العكس) مرفوض.
        // لو "هل تطلبت التذكرة فاتورة؟" = نعم، لازم فاتورة واحدة صحيحة على الأقل من الـ 3 خانات.
        var amounts = invoiceAmounts ?? new List<decimal?>();
        var invoiceFiles = invoiceImages ?? new List<IFormFile>();
        var slotCount = Math.Max(amounts.Count, invoiceFiles.Count);
        var invoicesToCreate = new List<(decimal Amount, IFormFile Image)>();

        for (var i = 0; i < slotCount; i++)
        {
            var amount = i < amounts.Count ? amounts[i] : null;
            var image = i < invoiceFiles.Count ? invoiceFiles[i] : null;
            var hasAmount = amount.HasValue && amount.Value > 0;
            var hasImage = image is not null && image.Length > 0;

            if (!hasAmount && !hasImage)
                continue;

            if (hasAmount != hasImage)
            {
                TempData["ToastError"] = UiText.T("كل فاتورة لازم يكون ليها مبلغ وصورة مع بعض — مينفعش واحد من غير التاني.");
                return redirectBack;
            }

            if (!image!.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ToastError"] = UiText.T("صور الفواتير لازم تكون صور فقط.");
                return redirectBack;
            }

            invoicesToCreate.Add((amount!.Value, image));
        }

        if (requiredInvoice && invoicesToCreate.Count == 0)
        {
            TempData["ToastError"] = UiText.T("لازم ترفع فاتورة واحدة على الأقل (مبلغ + صورة) لأن التذكرة دي محتاجة فاتورة.");
            return redirectBack;
        }

        var resolvedById = currentUser?.Id;

        // 2026-10-10 (positions plan, phase 5): several people may handle the same branch — the first one to resolve
        // wins. CLAIM the row with a conditional UPDATE inside a transaction (same pattern as quotation approval): a
        // second, simultaneous resolve waits on the row lock, then matches 0 rows and is refused with who resolved it.
        await using var tx = await ((DbContext)_context).Database.BeginTransactionAsync();
        var claimed = await _context.Tickets
            .Where(t => t.Id == ticket.Id && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TicketStatus.Resolved)) == 1;
        if (!claimed)
        {
            await tx.RollbackAsync();
            var last = await _context.TicketStatusLogs.AsNoTracking()
                .Where(l => l.TicketId == ticket.Id && l.Status == TicketStatus.Resolved)
                .OrderByDescending(l => l.ChangedAt).Select(l => new { l.ChangedById, l.ChangedAt }).FirstOrDefaultAsync();
            var byName = last?.ChangedById is null ? null : (await _userManager.FindByIdAsync(last.ChangedById))?.FullName;
            TempData["ToastError"] = byName is null
                ? UiText.T("التذكرة اتحلت أو اتقفلت بالفعل.")
                : UiText.T("التذكرة اتحلت بالفعل — حلّها: {0}. مفيش إجراء مطلوب منك.", byName);
            return redirectBack;
        }

        foreach (var image in images)
        {
            await using var stream = image.OpenReadStream();
            var url = await _fileStorage.SaveAsync(stream, image.FileName, image.ContentType, HttpContext.RequestAborted);
            ticket.Attachments.Add(new TicketAttachment { FileUrl = url, Purpose = AttachmentPurpose.Resolution });
        }

        foreach (var (amount, image) in invoicesToCreate)
        {
            await using var stream = image.OpenReadStream();
            var url = await _fileStorage.SaveAsync(stream, image.FileName, image.ContentType, HttpContext.RequestAborted);
            ticket.Invoices.Add(new Invoice
            {
                Amount = amount,
                ImageUrl = url,
                CreatedById = resolvedById ?? string.Empty,
                CreatedAt = DateTime.UtcNow
            });
        }

        ticket.RequiredInvoice = requiredInvoice;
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
        await tx.CommitAsync();

        TempData["ToastSuccess"] = UiText.T("تم تسجيل حل التذكرة، وبانتظار اعتماد مدير الجودة.");
        return redirectBack;
    }

    /// <summary>
    /// Validator action (QualityManager only): approves a Resolved ticket's fix and closes it for
    /// good. Can only be reached from "Resolved" — a ticket can't be closed unless the Handler
    /// resolved it first (ticket-workflow rule, 2026-09-15). Unaffected by department routing —
    /// validation always stays with QualityManager regardless of which department resolved it.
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
            TempData["ToastError"] = UiText.T("التذكرة لازم تكون بحالة \"تم الحل\" قبل اعتماد إغلاقها.");
            return redirectBack;
        }

        var closedById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        // 2026-10-06 (maintenance phase 2): a ticket with a work order closes only at stage 8 (after the
        // branch confirmed receipt), and only when every invoice is Approved/Paid (or «بدون تكلفة»).
        // Records who closed it and in which role. Tickets without a work order: unchanged.
        var workOrder = await _context.WorkOrders
            .Include(w => w.Ticket)
            .Include(w => w.Invoices)
            .FirstOrDefaultAsync(w => w.TicketId == ticket.Id);
        if (workOrder is not null)
        {
            if (workOrder.Stage != WorkOrderStage.Closure)
            {
                TempData["ToastError"] = UiText.T("أمر العمل لازم يكون مؤكد الاستلام من مدير الفرع قبل الإغلاق.");
                return redirectBack;
            }
            if (!WorkOrderService.InvoicesAllowClosing(workOrder, workOrder.Invoices.ToList()))
            {
                TempData["ToastError"] = UiText.T("مينفعش تقفل أمر العمل قبل اعتماد كل فواتيره.");
                return redirectBack;
            }

            var role = WorkOrderService.ActorRole(User);
            workOrder.ClosedAt = DateTime.UtcNow;
            workOrder.ClosedById = closedById;
            workOrder.ClosedByRole = role;
            _workOrders.Move(workOrder, WorkOrderStage.Closed, closedById ?? string.Empty, role, "إغلاق", syncTicketStatus: false);
        }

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

        TempData["ToastSuccess"] = UiText.T("تم اعتماد الحل وقفل التذكرة.");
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
            TempData["ToastError"] = UiText.T("التذكرة لازم تكون بحالة \"تم الحل\" قبل رفض حلها وإعادة فتحها.");
            return redirectBack;
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            TempData["ToastError"] = UiText.T("لازم تكتب سبب رفض الحل قبل إعادة فتح التذكرة.");
            return redirectBack;
        }

        var changedById = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        // 2026-10-06 (maintenance phase 2): a ticket with a work order reopens only at stage 8, and the
        // work order goes back to stage 5 (Execution). Tickets without a work order: unchanged.
        var workOrder = await _context.WorkOrders.Include(w => w.Ticket).FirstOrDefaultAsync(w => w.TicketId == ticket.Id);
        if (workOrder is not null)
        {
            if (workOrder.Stage != WorkOrderStage.Closure)
            {
                TempData["ToastError"] = UiText.T("إعادة فتح أمر العمل متاحة بعد تأكيد استلام الفرع بس.");
                return redirectBack;
            }

            workOrder.ExecutionCompletedAt = null;
            _workOrders.Move(workOrder, WorkOrderStage.Execution, changedById ?? string.Empty,
                WorkOrderService.ActorRole(User), rejectionReason.Trim(), syncTicketStatus: false);
        }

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

        // 2026-09-26: notify the original Handler (whoever submitted the rejected resolution).
        await _notifications.NotifyTicketReopenedAsync(ticket.Id, rejectionReason);

        TempData["ToastSuccess"] = UiText.T("تم رفض الحل وإعادة فتح التذكرة.");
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

    /// <summary>
    /// Whether the current caller may resolve a ticket with these properties (2026-09-16): a
    /// ticket with a department assigned may only be resolved by that department's manager; a
    /// ticket with no department keeps the original rule — must be a BranchManager with access to
    /// the ticket's branch. Also requires the ticket to actually be in a resolvable state (Open or
    /// Reopened). Shared by Index/Details (to decide whether to show "حل التذكرة") and Resolve (to
    /// enforce the same rule server-side) so the button never shows where the POST would be
    /// rejected, and vice versa.
    /// 2026-10-02: internal so Dashboard/BranchHome («مطلوب منك النهارده») decides its «رفع صور
    /// الإصلاح» button with this exact rule.
    /// </summary>
    internal static bool CanResolveTicket(int? assignedDepartmentId, string status, bool isBranchActor, int? managedDepartmentId)
    {
        if (status != nameof(TicketStatus.Open) && status != nameof(TicketStatus.Reopened))
            return false;

        if (assignedDepartmentId.HasValue)
            return managedDepartmentId.HasValue && managedDepartmentId == assignedDepartmentId;

        // 2026-10-10 (positions plan, phase 5): a ResolveTickets holder whose «فروعه» contains the ticket's branch
        // (was: the BranchManager with access to it). Several → the first one to resolve wins (Resolve claims the row).
        return isBranchActor;
    }

    /// <summary>The signed-in ApplicationUser, or null if the claim can't be resolved. Added
    /// 2026-09-16 alongside department support — several actions now need the full user (for
    /// ManagedDepartmentId), not just the id string GetOwnBranchIdAsync already extracts.</summary>
    private async Task<ApplicationUser?> GetCurrentUserAsync()
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return userId is null ? null : await _userManager.FindByIdAsync(userId);
    }

    /// <summary>The current user's own ManagedBranchId, or null if they're not a BranchManager
    /// with a branch assigned yet. Used by Create (GET/POST) — a BranchManager only ever files a
    /// manual ticket against their own branch, no branch picker needed.</summary>
    private async Task<int?> GetOwnBranchIdAsync()
    {
        var user = await GetCurrentUserAsync();
        return user?.ManagedBranchId;
    }

    /// <summary>2026-10-07: QualityManager / OperationsManager choose the branch of a manual ticket; the BranchManager uses its own.</summary>
    private async Task<bool> PicksBranchAsync() => !await ActsAsBranchManagerAsync();

    /// <summary>2026-10-10 (phase 4): one ticket against a ViewTickets scope (same rule as the Index filter).</summary>
    private static bool TicketVisible(ScopeSpec spec, int branchId, int? assignedDepartmentId, string? createdById) =>
        spec.IsAll || spec.BranchIds.Contains(branchId)
        || (spec.DepartmentId.HasValue && assignedDepartmentId == spec.DepartmentId)
        || spec.AllowsUser(createdById);

    private bool? _actsAsBranchManager;

    /// <summary>2026-10-09 (positions plan, phase 2): "acts as a branch manager" (own-branch tickets, resolves
    /// branch tickets, no branch picker) = holds ViewBranchHome — was the BranchManager role.</summary>
    private async Task<bool> ActsAsBranchManagerAsync() =>
        _actsAsBranchManager ??= (await _authorization.AuthorizeAsync(User, Policies.ViewBranchHome)).Succeeded;

    private async Task<TicketCreateViewModel> BuildTicketCreateViewModelAsync(int? selectedBranchId = null)
    {
        var ticketTypes = await _context.TicketTypes
            .Where(tt => tt.IsActive)
            .OrderBy(tt => tt.Name)
            .Select(tt => new TicketTypeOption { Id = tt.Id, Name = UiLanguage.IsEnglish && tt.NameEn != null ? tt.NameEn : tt.Name })
            .ToListAsync();

        var departments = await _context.Departments
            .Where(d => d.IsActive)
            .OrderBy(d => d.Name)
            .Select(d => new DepartmentOption { Id = d.Id, Name = UiLanguage.IsEnglish && d.NameEn != null ? d.NameEn : d.Name })
            .ToListAsync();

        var vm = new TicketCreateViewModel
        {
            TicketTypes = ticketTypes,
            Departments = departments,
            // 2026-10-08: maintenance type → maintenance department pre-selected on the form (flags, never names)
            MaintenanceTicketTypeId = await _context.TicketTypes
                .Where(tt => tt.IsMaintenance && tt.IsActive).Select(tt => (int?)tt.Id).FirstOrDefaultAsync(),
            MaintenanceDepartmentId = await _context.Departments
                .Where(d => d.IsMaintenance && d.IsActive).Select(d => (int?)d.Id).FirstOrDefaultAsync()
        };
        if (await PicksBranchAsync())
        {
            vm.PicksBranch = true;
            vm.SelectedBranchId = selectedBranchId;
            vm.Branches = await _context.Branches
                .Where(b => b.IsActive)
                .OrderBy(b => b.Name)
                .Select(b => new TicketTypeOption { Id = b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
                .ToListAsync();
        }
        return vm;
    }

    /// <summary>
    /// BranchManager-role users keyed by the single branch each manages (ApplicationUser.
    /// ManagedBranchId) — the ticket's "Assigned To" per the ticket-workflow rules (2026-09-15),
    /// since every ticket source currently hands off to the branch's Branch Manager by default.
    /// Shared by Index/Branch/Details so there's one lookup, not three. A ticket routed to a
    /// department (2026-09-16) overrides this for display purposes — see
    /// TicketRow.AssignedToDepartmentName — but this dictionary itself is unchanged.
    /// </summary>
    private async Task<Dictionary<int, ApplicationUser>> GetManagerByBranchIdAsync()
    {
        // 2026-10-09 (phase 2): branch managers = holders of ViewBranchHome (was the BranchManager role).
        var branchManagers = await _permissions.UsersHoldingAsync(Policies.ViewBranchHome);
        return branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
    }

    private async Task<TicketDetailsViewModel> BuildTicketDetailsViewModelAsync(Ticket ticket, ApplicationUser? currentUser)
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

        // 2026-10-07: «أنشأها: {name} · {role}» — QualityManager / OperationsManager can open tickets too now.
        var creator = string.IsNullOrEmpty(ticket.CreatedById) ? null : await _userManager.FindByIdAsync(ticket.CreatedById);
        // 2026-10-09 (phase 2): the creator's position name (role label only for a user with no position).
        var creatorPosition = creator is null ? null : await PositionLabels.ForUserAsync(_context, _userManager, creator);

        var managerByBranchId = await GetManagerByBranchIdAsync();
        managerByBranchId.TryGetValue(ticket.BranchId, out var assignedManager);

        // 2026-10-06: a ticket with a work order can't be resolved here (maintenance module).
        var workOrderInfo = await _context.WorkOrders.Where(w => w.TicketId == ticket.Id)
            .Select(w => new { w.Id, w.Stage }).FirstOrDefaultAsync();
        var workOrderId = workOrderInfo?.Id;
        // 2026-10-06 (phase 2): stage 7 actions show only to the branch's actors (the POST re-checks).
        // 2026-10-10 (positions plan, phase 5): every ConfirmMaintenanceWork holder whose «فروعه» contains the branch.
        var canConfirmMaintenance = workOrderInfo?.Stage == WorkOrderStage.BranchConfirmation && currentUser is not null
            && (await _hierarchy.ActorBranchIdsAsync(currentUser, Policies.ConfirmMaintenanceWork)).Contains(ticket.BranchId);
        var canResolve = workOrderId is null && CanResolveTicket(
            ticket.AssignedToDepartmentId,
            ticket.Status.ToString(),
            currentUser is not null && (await _hierarchy.ActorBranchIdsAsync(currentUser, Policies.ResolveTickets)).Contains(ticket.BranchId),
            currentUser?.ManagedDepartmentId);

        return new TicketDetailsViewModel
        {
            Id = ticket.Id,
            BranchName = UiLanguage.Pick(ticket.Branch.Name, ticket.Branch.NameEn),
            TicketTypeName = UiLanguage.Pick(ticket.TicketType.Name, ticket.TicketType.NameEn),
            Severity = ticket.Severity.ToString(),
            Status = ticket.Status.ToString(),
            Description = ticket.Description,
            CreatedManually = ticket.CreatedManually,
            CreatedByName = NameOf(ticket.CreatedById) ?? UiText.T("غير معروف"),
            CreatedByRole = creatorPosition,
            CreatedAt = ticket.CreatedAt,
            AssignedToName = assignedManager?.FullName,
            AssignedToEmail = assignedManager?.Email,
            AssignedDepartmentName = ticket.AssignedToDepartment is null ? null : UiLanguage.Pick(ticket.AssignedToDepartment.Name, ticket.AssignedToDepartment.NameEn),
            CanResolve = canResolve,
            WorkOrderId = workOrderId,
            WorkOrderStage = workOrderInfo?.Stage,
            CanConfirmMaintenance = canConfirmMaintenance,
            ResolutionNotes = ticket.ResolutionNotes,
            ClosedAt = ticket.ClosedAt,
            ClosedByName = NameOf(ticket.ClosedById),
            CreationAttachments = ticket.Attachments
                .Where(a => a.Purpose == AttachmentPurpose.Creation)
                .Select(a => a.FileUrl)
                .ToList(),
            ResolutionAttachments = ticket.Attachments
                .Where(a => a.Purpose == AttachmentPurpose.Resolution)
                .Select(a => a.FileUrl)
                .ToList(),
            StatusLogs = ticket.StatusLogs
                .OrderBy(l => l.ChangedAt)
                .Select(l => new TicketStatusLogRow
                {
                    Status = l.Status.ToString(),
                    ChangedAt = l.ChangedAt,
                    ChangedByName = NameOf(l.ChangedById) ?? UiText.T("النظام"),
                    Notes = l.Notes
                })
                .ToList()
        };
    }
}
