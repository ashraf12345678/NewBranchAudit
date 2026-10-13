# BranchAudit — Notifications, department Tasks, and the "مهامي" inbox

> Created 2026-09-26. Read this when touching notifications (header bell), WorkTasks, "مهامي"
> (Tasks/Index), or anything that decides who a ticket's Handler is.

## Notifications + Tasks + unified "مهامي" (2026-09-26)

**Requested as**: in-app notifications (no SignalR/polling), department-manager tasks, and one
"مهامي" page aggregating a user's current work. Must reuse the existing Ticket/Visit workflows.

### Key facts found in discovery
- **Ticket Handler is derived, never stored** (`Ticket.AssignedToUserId` is dead): routed to a
  department → that department's manager (`ManagedDepartmentId`); otherwise → the branch's
  BranchManager (`ManagedBranchId` = BranchManager branch access). `TicketsController.CanResolveTicket`
  is the per-request form; `Services/TicketHandlerService` states the same rule as "who handles
  ticket X" / "which tickets does user U handle". **Keep the two in sync.**
- **Original Handler on reopen** = the user who submitted the resolution: latest `TicketStatusLog`
  with `Status = Resolved` (`ChangedById`). Fallback: current Handler(s).
- **Department manager** = `ApplicationUser.ManagedDepartmentId != null` (any role; no other rule).
- **Upcoming visit** = `!IsCompleted && ScheduledDate >= AppClock.Today` — now one extension,
  `Services/VisitQueries.UpcomingFor`, used by DashboardController.SupervisorHome,
  VisitsController (per-supervisor next visit) and MyWorkService.

### Design
- Domain: `Notification`, `WorkTask` (not "Task" — clashes with System.Threading.Tasks.Task),
  enums `NotificationEntityType` (Ticket/Task/Visit), `WorkTaskStatus` (Pending=0/Done). Both
  entities inherit BaseEntity (CreatedAt default UtcNow). Configs in Infrastructure: user FKs
  without navigation (Restrict), enums as strings, indexes `(UserId, IsRead, CreatedAt)` and
  `(AssignedToUserId, Status)`. Migration `AddNotificationsAndWorkTasks` (+ `sql/…sql`).
- `Application/Common/Interfaces/INotificationService` (so the MediatR handler can call it);
  implemented by `WebApi/Services/NotificationService` (needs Identity via TicketHandlerService).
  All reads/updates take the user id and are scoped to it; creating notifications never throws
  (logged) — a notification failure never breaks the business operation.
- Triggers (all inside the existing workflows, after their SaveChanges):
  - `SubmitAuditCommandHandler` → `NotifyTicketAssignedAsync(generatedTicketIds, exclude: supervisor)`
    (covers the MVC form and `/api/audits`, which both go through this handler).
  - `TicketsController.Create` (manual) → same, excluding the creator (no-department tickets are
    handled by the creating branch manager → only other managers of that branch are notified;
    department-routed → the department manager).
  - `TicketsController.Reopen` → `NotifyTicketReopenedAsync` (original Handler).
  - `VisitsController.Create` → one notification per scheduling action (recurring group = one,
    pointing at the first visit). `VisitsController.Update` → the supervisor when the visit is
    newly theirs or its date changed (branch/template-only edits don't notify).
  - `TasksController.Create` → the assignee.
  - Deliberately **no** notification when a branch/department manager is changed (implicitly
    re-routes open tickets; not a ticket operation) or on automatic recurrence top-ups.
- UI: `NotificationBellViewComponent` (+ `Views/Shared/Components/NotificationBell/Default.cshtml`)
  in the header for signed-in users — unread badge + 10 newest; each item is a POST form to
  `Notifications/Open/{id}` (ownership check → mark read → redirect via `Services/EntityLinks`:
  Ticket → `Tickets/Details?ticketId=`, Task → `Tasks/Details/{id}`, Visit → `Visits/Details/{id}`);
  "تحديد الكل كمقروء" → `Notifications/MarkAllRead`. Panel toggled by a generic `[data-dropdown]`
  helper in `site.js` (outside click / Esc closes). Sidebar "المهام" link for everyone.
- "مهامي" (`Tasks/Index`, `MyWorkService`): pending WorkTasks assigned to the user + tickets they
  handle whose status is not Resolved/Closed/Rejected (i.e. Open/InProgress/Reopened) + upcoming
  visits (supervisors only; runs the same lazy recurrence top-up as the visit pages). Sorted by due/
  visit date, else creation date (UTC date), then CreatedAt, type, id. "مهمة جديدة" only for
  department managers.

### Verified (2026-09-26)
50-check end-to-end HTTP script against a local run (temp users created through Employees, the QM
temporarily pointed at department "الجودة"; every row restored/deleted afterwards — DB back at the
exact baseline): dropdown = active members of the managed department only; forged cross-department
POST rejected; non-managers get AccessDenied on GET and POST; task + visit notifications and badge;
audit → auto ticket → both branch managers notified, submitter not; manual ticket → other branch
manager only; department-routed → department manager only and not in the branch manager's مهامي;
Resolved drops out of مهامي and Reopened comes back; reopen notifies the resolver only; opening
another user's notification → 404 and it stays unread; notification redirects for all three types;
other users can't view/complete a task, the creator can view but not complete; Done tasks leave
مهامي; mark-all-read resets only the caller's badge. `dotnet build` 0/0.

### Known issues / flagged (not changed)
- **Data**: the QualityManager manages "قسم الجودة" (id 3) but all Quality members are in "الجودة"
  (id 4, created by RoleDepartmentMapping), and "فريق التشغيل"/"فريق الصيانة" vs "التشغيل" likewise —
  so department managers currently have **no assignable members**. Fix by pointing
  `ManagedDepartmentId` at the role-mapped departments (Departments admin screen) or merging them.
- A department manager whose role lacks `Policies.ViewTickets` (e.g. a Supervisor managing a
  department) is a Handler (can resolve per ResolveTickets) but the ticket link in a notification /
  مهامي hits the controller-level ViewTickets policy → AccessDenied. Pre-existing policy gap.
- Old notifications for tickets/visits later deleted or reassigned still link to them; the target
  page then applies its own authorization (404/403).

## Task targets: person / whole team / all branches / one branch (2026-09-26, later)

**Requested as**: when adding a task, choose whether it is for one person, the whole team, all
branches, or one branch. User decisions (asked): multi-recipient = **one copy per person** (each
completes their own); a branch task goes to **the branch manager**; **any department manager** may
send to branches (crossing departments), while Person/Team stay limited to their own department.

- `WorkTask.Target` (`WorkTaskTarget`), `BranchId` (branch copies), `BatchId` (all copies of one
  submission). Migration `AddWorkTaskTargets`.
- `TasksController.Create` resolves recipients server-side: Person → active member of the managed
  department; Team → all active members minus the manager; AllBranches → the active BranchManager
  of each active branch (branches without one are skipped and counted in the toast); Branch → that
  branch's manager (rejected if it has none / is inactive). An unbindable/forged target value is
  rejected explicitly (MVC would otherwise silently default it to Person). One notification per
  copy (branch name included).
- `Tasks/Details`: shows "أُرسلت إلى" + branch; the **creator** of a multi-recipient batch sees
  "متابعة التنفيذ — نفذها X من N" with a per-recipient list (recipients don't). "مهامي" labels branch
  copies "مهمة لفرع …".
- Form (`Views/Tasks/Create.cshtml`): four radio cards with live counts; the matching field (person
  / branch picker showing each branch's manager, branches without a manager disabled) is shown by a
  small inline script.
- Verified: 25-check HTTP test (temp supervisor + temp branch manager for a branch without one; all
  test rows deleted afterwards, the user's own task #3 / notification #10 kept) — each target creates
  the right copies/recipients/BatchId/notifications; branch without manager, inactive branch, forged
  target, and cross-department Person all rejected; recipients see their copies, not the progress
  list; progress updates when one copy is done; branch managers still can't create tasks.
  `dotnet build` 0/0.

## "المهام المرسلة" — follow up tasks you sent (2026-09-26, later)

User question: "لو عايز اشوف مهمه وصلت لفين اشوفها ازاي" — the creator could only see progress right after creating (redirect to Details); "مهامي" lists tasks sent TO you. Added:
- `TasksController.Sent` (`Tasks/Sent`): every task the caller created (`CreatedByUserId == caller`), one row per submission (grouped by `BatchId`; older tasks without one stand alone), newest first: title, target label, recipient (name/branch for one, "N مستلم" for many), sent date, due date (red + "(متأخرة)" when overdue and not all done), "نفذها X من N" / "خلصت" + progress bar. Row → first copy's Details (creator sees the per-recipient list there).
- Tab bar partial `Views/Tasks/_TasksTabs.cshtml` ("مهامي" / "المهام المرسلة") on both pages; shown on مهامي for department managers or anyone who has sent tasks (`MyWorkViewModel.ShowSentTab`).
- `Tasks/Details`: breadcrumb goes back to "المهام المرسلة" when opened by the creator (`ViewerIsCreator`); for a multi-recipient batch the "المسؤول عن التنفيذ" field shows "N مستلم (التفاصيل تحت)" instead of just the first copy's assignee. `TargetLabel()` helper shared by Sent and Details.
- Verified: 17-check HTTP test (one temp supervisor; test rows deleted, the user's real tasks ≤ #17 / notifications ≤ #24 kept) — one row per batch, older task included, newest first, counts update after completion, 100%/"خلصت", no tab / nothing listed for a non-manager, breadcrumbs. `dotnet build` 0/0. No schema change.

## Task comments — one shared conversation per task (2026-09-27)

**Requested as**: comments on tasks. Proposed a private thread per copy; the user chose **one shared conversation**: everyone in the task (the creator + every recipient of the same submission) sees and writes the same thread. Deferred (proposed, not requested): images in comments, unread counters, edit/delete.

- `TaskComment` (`BatchId` = conversation key, `AuthorUserId`, `Body` ≤ 2000, `IsSystem`), migration `AddTaskComments` (also backfills `WorkTasks.BatchId` where NULL).
- `TasksController`: `Details` loads the thread (oldest first; author name, "أنت" for own, tag "منشئ المهمة" or "فرع X"; `ParticipantCount`); `Comment(id, body)` POST — `id` = any copy the caller can open (same check as Details), empty/over-2000 rejected via toast, redirects to `Details/{id}#comments`; notifies **every other participant**, each linked to **their own copy** (creator → first copy). `Complete` adds a system line "نفذ المهمة" (author = completer, no notification). `Sent` shows a comment count per row (system lines excluded). Participants = distinct recipients of the batch + the creator (`GetParticipantsAsync`).
- `EnsureBatchIdAsync`: safety net — a task with no BatchId gets one on the spot (`ExecuteUpdate … WHERE BatchId IS NULL`). Needed in practice: the user's own app applied the migration from a build made before the backfill line was added, so task #3 stayed NULL until fixed by hand (`UPDATE WorkTasks SET BatchId = NEWID() WHERE BatchId IS NULL`) — the safety net makes that situation harmless.
- `Services/TimeAgoText` — shared "منذ …" helper (bell + comments).
- Verified: 22-check HTTP test + 4 re-checks (3 supervisors/outsider temp users, all test rows deleted afterwards by task/user, the user's data kept): shared thread visible to all recipients and the creator in order; notifications to all others each to their own copy, none to the author; outsider 404 on read and write; empty rejected; line breaks kept; system line on completion without notifications; Sent comment count; old task shows its conversation. `dotnet build` 0/0.
- Test-script gotcha: the header bell's dropdown repeats notification text (task titles, comment previews) before the page content — scope HTML assertions to the relevant section.

## Real-time task comments with SignalR (2026-09-27, later)

User request: "عايز كومنتات تظهر ريل تايم" (lifts the original feature's "no SignalR/polling" constraint — for task comments only; the bell is still refresh-based).

- **Server**: `builder.Services.AddSignalR()`, `app.MapHub<TaskCommentsHub>("/hubs/task-comments")` (built into ASP.NET Core 8 — no NuGet package). `Hubs/TaskCommentsHub` (`[Authorize]`, cookie auth): only `JoinTask(taskId)` → joins group `task-batch-{BatchId:N}` **only if** the caller is the creator or a recipient of that task (else returns false). Comments are NOT sent through the hub — still POSTed to `TasksController.Comment` (validation, notifications), which then broadcasts `commentAdded` to the group.
- **`Services/TaskConversationService`** (`ITaskConversationService`) — now the single place for: access check + BatchId safety net (`GetConversationForUserAsync`), participants, the rendered thread, and `BroadcastAsync` (via `IHubContext`). `TasksController` uses it (its private participants/EnsureBatchId helpers were removed).
- **`TasksController`**: `Comment` returns JSON (`{id}` / 400 `{error}`) when called with `X-Requested-With: fetch`, still redirects for a plain form post; `Complete` broadcasts its "نفذ المهمة" system line; new `CommentsThread(id)` GET returns the `_TaskComments` partial (same access rule) for re-sync after a reconnect.
- **Client**: `wwwroot/lib/microsoft-signalr/signalr.min.js` (v8.0.7, MIT, `LICENSE.txt` next to it — served locally, not from a CDN) + `wwwroot/js/task-comments.js` (both with `asp-append-version`), loaded only on `Tasks/Details`. Joins the group, appends incoming comments using the **same markup as `Views/Tasks/_TaskComments.cshtml`** (keep in sync; all text via `textContent`), de-duplicates by comment id, updates the counter, sends with fetch (Ctrl+Enter too), shows a live-status dot ("مباشر" / "جاري الاتصال…" / "غير متصل"), auto-reconnects and then re-syncs the thread HTML. The author's own comment arrives through the same broadcast (single code path).
- **Hosting**: SignalR uses WebSockets when available and falls back to Server-Sent Events / long polling automatically — on IIS/shared hosting, enabling the "WebSocket Protocol" feature is better but not required. Single server assumed (no backplane); a multi-server deployment would need Azure SignalR / Redis backplane.
- **Verified** (2 live headless Edge pages + HTTP clients; test task/users deleted afterwards, user's own data kept): both pages connect live; a comment sent from one page appears on the other in **176 ms** with no reload, as "أنت" + cleared box on the sender; creator tag, counter update; a third user's fetch post (JSON 200) reaches both pages; HTML in comments shown as text; empty → 400; system line live; outsider's `JoinTask` → false and receives nothing; `CommentsThread` 404 for outsiders / HTML for participants; forced long polling still delivers. `dotnet build` 0/0. No schema change.
- **Not live (by design, for now)**: the "متابعة التنفيذ" progress table and the header bell — both update on refresh.

## Comments: Enter sends (2026-09-27)

`wwwroot/js/task-comments.js`: Enter in the comment box sends (same `send()` as the button); Shift+Enter inserts a new line; ignored while an IME is composing (`e.isComposing`). `send()` returns early if the box is empty or a send is already in flight (`submit.disabled`), so Enter pressed twice / held sends once. Placeholder in `Views/Tasks/Details.cshtml` mentions both keys. Multi-line comments are stored with CRLF (browser form normalization) and rendered with `whitespace-pre-line`. Verified with real CDP key events in headless Edge: empty Enter → nothing, Shift+Enter → newline no POST, Enter → sent + box cleared, double Enter → one comment. Testing gotcha: `signalr.min.js` leaks globals `t`/`e`, so wrap injected page scripts in an IIFE.

## 2026-10-01 — Visit cancelled notification

`CancelVisitCommandHandler` (Visits page "حذف" = soft cancel, see `visits-audits.md` 2026-10-01) sends **one** notification per action to the visit's supervisor. Like the others, it is stored in Arabic: `تم إلغاء زيارة {branch.Name} بتاريخ {yyyy-MM-dd}`. For "this and all following" with more than one row, it ends `… وكل الزيارات المتكررة بعدها (N زيارات)`. `RelatedEntityType = Visit`, id = the visit the admin clicked. The link (`Visits/Details/{id}`) shows a "تم إلغاء هذه الزيارة" state instead of a 404. Cancelled visits no longer appear in "مهامي": `VisitQueries.UpcomingFor` now applies `VisitRules.NotCancelled()`. Verified on a DB copy: one notification per action (including a 5-row series cancel), correct text, and the link opens the cancelled Details.

## 2026-10-02 — Tasks/Create: preselect + local returnUrl (for «مراقبة الفروع»)

`TasksController.Create` GET takes optional `target`/`branchId` to preselect the form. POST takes an optional `returnUrl` (`Url.IsLocalUrl` only). With it, success redirects back with the usual toast, and validation errors redirect back with a `ToastError` instead of re-rendering the form. Recipient rules, notifications and «مهامي» are unchanged. It is used by the «مهمة جديدة» modal (target=Branch) and «مهمة لعدة فروع» (`?target=AllBranches`) on Dashboard/BranchesOverview. Details and verification: `dashboards.md` 2026-10-02.

## 2026-10-02 — Employee Assessments in «مهامي» and the bell

Full feature: `assessments.md`.
- `NotificationEntityType.AssessmentAssignment` (= 3, appended; string column, no migration needed for it). `EntityLinks` → `MyAssessments/Open/{assignmentId}`, which sends the assignee to the exam (or its latest result) and a `ManageAssessments` user to the exam's results page; anyone else 404. Bell icon `graduation-cap`.
- Stored (Arabic) notifications: assign («اتسندلك امتحان جديد: … — مطلوب قبل yyyy-MM-dd», one per user via the new `INotificationService.NotifyManyAsync`), reminder (automatic ≤ 2 days before due, or the QM's «تذكير»), submission → the assigner (score + ناجح/راسب, «اتسلّم تلقائيًا», «بانتظار اعتمادك»), release, cancel. No notification for automatic recurring follow-ups (same as visit top-ups); their reminder covers it.
- `MyWorkService.GetItemsAsync`: for a user with assignments, first grades expired attempts and runs the recurrence/reminder top-up, then adds open + available exams (not waiting for release) as `Type = AssessmentAssignment` («امتحان: …», due date, late/today flags, `AssessmentInProgress`). `CountAsync` counts the same set read-only. Tasks/Index shows them with a violet badge and «… · N امتحان» in the subtitle.
- Verified (DB copy): bell shows the assign + reminder notifications; «مهامي» lists the exams; the assigner gets the submission notification; Open dispatch for assignee and QM; cancel notification.

## 2026-10-07 — MaintenanceManager: no tickets at all, work orders only; «مهامي» on the maintenance home

**Request:** remove tickets from the MaintenanceManager entirely (sidebar, policies, links, notifications, badges) after moving everything it needs onto work-order pages; add a «مهامي» card (existing Tasks feature) to its maintenance home. No change for other roles.

**Policies (Program.cs) — before → after:**
- `ViewTickets`: BranchManager, CEO, QM, Ops, **MaintenanceManager** → BranchManager, CEO, QM, Ops.
- `ResolveTickets`: BranchManager, Supervisor, QM, Ops, **MaintenanceManager** → BranchManager, Supervisor, QM, Ops.
- Unchanged (MaintenanceManager was never in them): `ValidateTickets` (QM, Ops), `CreateTickets` (BranchManager). `TicketsController` is class-level `ViewTickets`, so every `Tickets/*` URL is AccessDenied for the MaintenanceManager.

**Ticket data moved onto `WorkOrders/Details`:** it already had ticket number, branch, reporter (+ role), description and the ticket's creation photos («قبل»). Added: ticket date, ticket status, severity, due date, and a collapsible «سجل حالة التذكرة» (TicketStatusLogs: status, by, when, notes). New `MaintenanceText.TicketStatusLabel` / `SeverityLabel`; VM `TicketCreatedAt/TicketStatus/TicketSeverity/TicketDueDate/TicketLog/CanViewTicket` + `WorkOrderTicketLogRow`.

**Ticket links the MaintenanceManager could see — replaced:**
- `WorkOrders/Details` «من التذكرة #N» → a link only with `ViewTickets`, plain text otherwise.
- `MaintenanceBranches` «تذاكر الفرع» → already gated by `CanViewBranchTickets` (= `ViewTickets`), now hidden for it automatically.
- Notifications: new ones — `NotificationService.TicketTargetsAsync` turns a ticket notification for a MaintenanceManager into a **WorkOrder** notification (ticket has a work order) or skips it (no work order — it couldn't open it); used by `NotifyTicketAssignedAsync` and `NotifyTicketReopenedAsync`. Stored ones — `NotificationsController.Open`: a Ticket notification opened by a MaintenanceManager redirects to the work order, or to its landing page with a toast when there is none.
- «مهامي»/Tasks: `MyWorkService.GetItemsAsync` and `CountAsync` no longer add handled tickets for the MaintenanceManager (so the Tasks list and the sidebar «المهام» badge have no tickets); `Tasks/Index`'s summary line drops «تذكرة/زيارة» for it.
- Already fine: work-order lists, maintenance home worklist and invoice rows, maintenance invoices, approvals and assets all link to work orders; the sidebar «التذاكر» item and its badge disappear because they follow `ViewTickets` (SidebarDataService returns `OpenTickets = null`); the header has no ticket count; the backfill page (QM/Ops only) keeps its ticket links.

**Tickets that can become invisible to the MaintenanceManager:**
- Routed to the maintenance department but without a work order (the earlier bug) → covered by «إنشاء أوامر العمل الناقصة» (QM/Ops, Open/InProgress/Reopened) and the maintenance-home link «N تذكرة … مالهاش أمر عمل».
- Routed to an **unflagged** department that a MaintenanceManager manages (e.g. «فريق الصيانة») → not backfillable (department isn't IsMaintenance). `DepartmentSetupService` now adds «فيه N تذكرة مفتوحة على قسم «X» مش ظاهرة لمدير الصيانة …» to the existing warning (Departments page + maintenance home for QM/Ops/MM). Fix = §5.4 re-route, then backfill.
- **Not handled (reported to the user):** work orders whose ticket is on a department the MaintenanceManager no longer manages (e.g. after the «قسم صيانة» flag or the manager moves) drop out of `WorkOrderService.ScopedAsync` for it. Resolved tickets on the maintenance department without a work order are not backfilled (QM/Ops finish them on the old approve flow).

**«مهامي» card (MaintenanceHome, MaintenanceManager only):** data = `WorkTasks` with `AssignedToUserId == me && Status == Pending` (the feature has only Pending/Done; `DueDate` is a business-local `DateOnly`; creator = `CreatedByUserId`). Top 4 rows: overdue first, then nearest due date, then undated, newest first within each; each row = title, «من {creator}», due date or «بدون موعد», state (متأخرة / مستحقة اليوم / جديدة / قيد التنفيذ) and links to `Tasks/Details`. Count chip = all open tasks; empty state «مفيش مهام مطلوبة منك»; footer «كل المهام ←» → `Tasks/Index`. «جديدة» = assigned in the last 24 hours (tasks have no seen flag). Placed in the side column above «فواتير بانتظار الاعتماد» as asked. Action line (shared `_HomeHeader`): «N مهام متأخرة» (danger) and «N مهام جديدة» (warning) right after the overdue work orders, non-zero only. Assignment notifications already exist (`NotificationEntityType.Task` → `Tasks/Details`, `[Authorize]` only), so they open correctly for this role — nothing new built.
- **Caveat:** `TasksController.Create` only lets a department's manager assign tasks to members of that department (or to branch managers). A MaintenanceManager who manages «الصيانة» is that department's manager, so today nobody can assign it a task — the card will normally show the empty state. Assignment rules were not changed.

**Files:** `Program.cs`, `Controllers/WorkOrdersController.cs`, `Controllers/NotificationsController.cs`, `Controllers/MaintenanceHomeController.cs`, `Services/NotificationService.cs`, `Services/MyWorkService.cs`, `Services/DepartmentSetupService.cs`, `Services/MaintenanceSettingsService.cs` (MaintenanceText), `Models/MaintenanceViewModels.cs`, `Views/WorkOrders/Details.cshtml`, `Views/MaintenanceHome/Index.cshtml`, `Views/Tasks/Index.cshtml`, `Resources/SharedResource.en.resx`. No entity or migration change.

**Build:** 0 warnings / 0 errors. **Not verified:** nothing was run for this change (no signed-in session, no database). Test checklist: MaintenanceManager sees no «التذاكر» anywhere and gets AccessDenied on `/Tickets`, `/Tickets/Details?ticketId=…`, `/Tickets/Branch`; work-order details shows ticket date/status/severity/due date/log and the «قبل» photos, «من التذكرة #N» is plain text; a new maintenance ticket notifies it with a work-order link and an old ticket notification opens the work order; «مهامي» shows its pending tasks (and the empty state when none) with counts in the action line; QM/Ops/CEO/BranchManager/Supervisor: tickets, notifications and homes unchanged.


## 2026-10-09 — Positions plan phase 2: role checks replaced by permissions

Every "is this user role X" decision in this area now asks for a permission (positions plan, `permissions.md` → "Phase 2" has the full table). In short: a "branch manager" = holder of `ViewBranchHome` (own-branch tickets, resolve, no branch picker, branch-manager lists, stage-7 notifications); ticket items in «مهامي» = holders of `ResolveTickets`; "the MaintenanceManager" for ticket→work-order redirects = holds `ViewMaintenance` but not `ViewTickets`; maintenance approvers = holders of `ApproveMaintenanceSpend`; stage-8 / branch-without-manager notifications = holders of `ValidateTickets`; group-visit results = holders of `DecideVisitGroups`; manual grading = holders of `ManageAssessments` (adds Ops — flagged). Handler rule unchanged: department tickets → `ManagedDepartmentId`. Stored `ActorRole` text in logs is unchanged (legacy). Build 0/0, **not run**.

## 2026-10-10 — Positions plan phases 4–6: scope, hierarchy, «فروعه» routing (pointer)

Built, NOT run; SQL `sql/AddUserBranchesAndEscalations.sql` not applied (after `SeedDefaultPositions.sql`).
- **Branch tickets' handler = EVERY ResolveTickets holder whose «فروعه» (UserBranch ∪ ManagedBranchId) contains the branch** (was the one branch manager). Stage-7 «تأكيد الاستلام» likewise uses ConfirmMaintenanceWork. First one to resolve/confirm wins (conditional UPDATE claim); the second is refused with the first one's name.
- Ticket / visit / audit / visit-group lists and pages follow the permission's scope (`IOrgScopeService.ScopeAsync`).
- Escalation of missed visits and overdue tickets/tasks (1/3/7 days, `EscalationService`), and approval routing (quotations, invoices, stage-8 close notices → the nearest covering approver above the requester), both through `IHierarchyResolver`.
- The employee form's «فروعه» picker is a multi-select; the branch manager is assigned only on the Branches screen.
Full details, the routing-point table (R1–R9), the smoke test and behaviour changes: `permissions.md` → "Phases 4–6".

## 2026-10-12 — Trello board («المهام»), phase 1

**Request:** `docs/design/tasks/PROMPT-trello-board.md` (mockups 05–07, behaviour from 03–04): rebuild «المهام» as a Trello-style board — inline add per column, drag & drop between/inside columns, quick edit (pencil / right-click) with «نقل», a card-details window (checklist, labels, attachments, cover, activity), the «قائمة» view, theme tokens, AR + EN. **Phase 2** (user-made columns, real boards, templates, @-mentions, calendar, live board) is NOT started — ask first.

**Decisions followed (prompt §0):** columns = `WorkTaskStatus` (Pending «جديدة» / InProgress «قيد التنفيذ» (new, = 2) / Done «تمت»), no «إضافة عمود» tile; every copy is its own card (`BatchId` groups, comments per batch); the board shows WorkTasks only, plus an «عندك كمان: N تذاكر · N زيارة · N امتحان» strip (zero parts hidden) → «قائمة»; the server is the truth (every change is a POST that re-checks access; a refused drag snaps back with a toast); nothing hard-deleted (archive = `IsArchived` on every copy; checklist items / attachments `IsActive`); dragging into «تمت» = the same code as «تم التنفيذ».

**What was built**
- **Domain + migration** `AddTaskBoard` (`sql/AddTaskBoard.sql`, run after `AddQuestionTaskTrigger.sql` with `sqlcmd -I`; NOT applied to any real DB): `WorkTaskStatus.InProgress`, `WorkTaskPriority`, `WorkTask.Position/Priority/IsArchived/CoverAttachmentId`, `TaskLabel`, `WorkTaskLabel`, `TaskChecklistItem`, `TaskAttachment`, `TaskLabelColors`. A hand-added data step numbers existing cards 1000·n per (assignee, status) (`;WITH`, safe inside the script's `BEGIN`).
- **"Open task" = `Application/Tasks/WorkTaskQueries.OpenTasks`** (not Done, not archived), now used by: `MyWorkService` (list + counts; new `CountByTypeAsync` for the strip), `MyTasksQuery` (maintenance/Ops home cards), `SidebarDataService` (badge = **my open task copies only**; it was the whole «مهامي» count), `EscalationService`, `DepartmentsController` (delete check), `DashboardController` / `BranchRowsQuery` (branch open tasks), `SentTasksQuery` (leaves out personal and archived tasks).
- **Services:**
  - `ITaskBoardService` — the access rule, boards, card mapping, Position (midpoint; renumbers the column when a gap is under 0.001), the details VM, tiles, labels.
  - `ITaskCompletionService` — the ONE status-change path. → Done: CompletedAt + «نفذ المهمة» + SignalR push + a **creator notification (new; Complete never notified before)**. Out of Done: «أعاد فتح المهمة», no notification. Pending ↔ InProgress: «نقل المهمة من «X» إلى «Y»».
  - `ITaskRecipientResolver` — the Create recipient rules, moved out of the controller unchanged; shared with QuickCreate.
  - `ITaskAttachmentService` — jpg/jpeg/png/webp/heic/pdf/docx/xlsx, ≤ 10 MB, ≤ 10 per upload. Checks the extension, the content type and the file signature. jpg/png/webp are re-encoded with ImageSharp (max 2000 px, EXIF dropped); HEIC is stored as is.
  - `IFileStorageService.SavePrivateAsync` / `GetPrivateFilePath` (new): `App_Data/uploads/{folder}`, gitignored, never served as static files.
- **Access:**
  - Participants = the copy's assignee and the batch creator.
  - Read-only = a manager above the assignee (the 2026-10-10 Details rule) or **the manager of the assignee's department** (new, needed for «كل الفريق»). Read-only viewers see the card without controls and without the conversation (as before).
  - Batch-level fields (title, description, due date, priority, labels, cover, archive, the assignee of a one-copy Person task) = the creator; applied to every copy.
  - Status and order = the copy's assignee. Checklist ticks/items, comments, uploads = participants. Removing an attachment = the creator or its uploader.
  - Refusals = 403 JSON. A forged Move on someone else's copy = 403; an unknown id = 404.
- **Boards (phase 1 = saved filters):**
  - «مهامي»: my copies, draggable.
  - «أرسلتها»: batches I created for others. «كل الفريق»: department managers, their members' tasks.
  - One per branch: my «فروعه» (`IOrgScopeService.ResponsibleBranchIdsAsync`) ∪ branches of my tasks.
  - Outside «مهامي», one card per batch at its aggregate status (all done → تمت; any started → قيد التنفيذ), not draggable, tooltip «الحالة بيغيّرها المستلم».
  - Star = favourite board (localStorage `raqib-tasks-fav`); opening «المهام» without `?board` jumps to it.
- **Personal tasks (new behaviour):** anyone can add a task from a column (creator = assignee = me, `Target = Person`, new `BatchId`, bottom of the column). «عيّن لـ» is only for department managers (the resolver's Person rule), and the assignee is notified. The full «+ مهمة جديدة» form is unchanged for managers (+ «عاجلة»); for everyone else the button opens the «جديدة» composer.
- **Views:**
  - `Tasks/Index` — board + list + modal. `_TaskCardTile` — one card.
  - `_TaskCard` — the details window; also full page through `Tasks/Details/{id}`, so notification links work.
  - `_MyWorkList` — «قائمة»: tasks grouped by status + chips الكل / متأخرة / من تدقيق / فيها مرفقات. Default under 640 px; the choice is kept in localStorage `raqib-tasks-view`.
  - `_TaskComments` — newest first, comment images in the lightbox group `task-{batch}`, file chips.
  - `_TaskScriptsConfig` (URLs, token, localized strings) and `Details` (wrapper). Create gains «عاجلة».
- **JS:**
  - `wwwroot/lib/sortablejs/` — 1.15.6, MIT, LICENSE beside it, served locally.
  - `js/task-pickers.js` (fetch helpers + popovers), `js/task-board.js`.
  - `js/task-card.js` — the details window by event delegation; after a change it re-fetches `Tasks/Card` and swaps each `[data-section]`, never `#comments`.
  - `js/task-comments.js` — now `initTaskComments(section)` → `{stop}`, with attachments, newest first.
  - Every image uses `data-lightbox` + `data-lightbox-type="image"` (the download URLs have no extension).
- **Theme tokens (site.css, both themes):** `--rgb-board-col` (#EFE6D6 / #191210), `--rgb-label-plum` (#7A4A86 / #8E5A9B; white text 6.7 / 5.1:1), `--rgb-label-success` (#3F6B52; white 6.1:1), `--rgb-qe-stack` / `-text` (espresso / cream, 14:1), `--rgb-on-label` (white). Board CSS = `css/task-board.css` (tokens only, logical properties). Lucide swaps `<i>` for `<svg>`, so icon selectors there use `:is(i, svg)`.
- **Localization:** ~130 new keys in `SharedResource.en.resx`. Stored system comments and notifications stay Arabic.

**Files:**
- Domain: `Enums/WorkTaskStatus.cs`, `Enums/WorkTaskPriority.cs`, `Entities/WorkTask.cs`, `Entities/TaskLabel.cs`, `TaskLabelColors.cs`, `WorkTaskLabel.cs`, `TaskChecklistItem.cs`, `TaskAttachment.cs`.
- Application: `Tasks/WorkTaskQueries.cs`, `Common/Interfaces/IApplicationDbContext.cs`, `IFileStorageService.cs`, `Audits/Commands/SubmitAudit/SubmitAuditCommandHandler.cs` (the revisit cleanup also treats attachments / labels / checklist items / archived as "worked on").
- Infrastructure: `Files/LocalFileStorageService.cs`, `Persistence/ApplicationDbContext.cs`, `Configurations/WorkTaskConfiguration.cs`, `Configurations/TaskBoardConfiguration.cs`, `Migrations/20261012173109_AddTaskBoard*`, the model snapshot.
- WebApi: `Controllers/TasksController.cs` (rewritten), `Services/TaskBoardService.cs`, `TaskCompletionService.cs`, `TaskRecipientResolver.cs`, `TaskAttachmentService.cs`, `TaskConversationService.cs`, `MyWorkService.cs`, `MyTasksQuery.cs`, `SentTasksQuery.cs`, `SidebarDataService.cs`, `EscalationService.cs`, `BranchRowsQuery.cs`, `Controllers/DashboardController.cs`, `Controllers/DepartmentsController.cs`, `Program.cs`, `Models/TaskBoardViewModels.cs`, `Models/TasksViewModels.cs`, the Tasks views above, `wwwroot/css/site.css`, `css/task-board.css`, the four JS files, `lib/sortablejs/`, `Resources/SharedResource.en.resx`.
- Also `.gitignore` and `sql/AddTaskBoard.sql`.

**Build:** `dotnet build` 0 errors, 10 warnings (the existing SixLabors.ImageSharp NuGet advisories). `has-pending-model-changes`: clean.

**Verified (2026-10-12)** on a throwaway copy of the dev DB (`BranchAuditDb_BoardTest`, `sql/AddTaskBoard.sql` applied with `sqlcmd -I`, four users given a test password on the copy only, app on :5199). The copy, its backup and the test uploads were deleted afterwards; the real `BranchAuditDb` was never touched.
1. QuickCreate in each column → a card with the server id. In the Done column → CompletedAt + system line.
2. Move جديدة → قيد التنفيذ → تمت: status, CompletedAt, the «نقل…» / «نفذ…» lines, one creator notification. Out of تمت → CompletedAt cleared, «أعاد فتح المهمة», no notification.
3. Reorder survives a reload. Repeated tight moves renumber the column (1000 / 2000 / 3000) as designed.
4. Move by another recipient, by the creator and by an outsider → 403; unknown id → 404; no antiforgery header → 400. The sent board renders `data-can-drag="0"`.
5. QuickUpdate of title / labels / due date by the creator → all 3 copies; a recipient → 403; a non-whitelisted field → 400.
6. The creator's checklist item lands on every copy, a recipient's on their copy only. Card «1/3» = details «33%». Outsider toggle → 404; a recipient removing a creator item → 403.
7. PNG + PDF upload. The image is served inline to a recipient of ANOTHER copy, the PDF as a download; outsider → 404; anonymous → login; nothing is reachable under a static path. A 12 MB file, an .exe and a fake PDF are rejected with the inline message.
8. Archive: a recipient → 403; the creator archives all copies; the card leaves the board and shows under «المؤرشفة»; Move on it → 400; restore is creator-only.
9. In Chrome (real UI): board in light + dark, the details window (dark), the quick-edit stack + «نقل» popover, composer Enter-save (stays open), a checklist tick refreshing its section, a live comment arriving newest-first, and a pointer-driven drag saved in the right order. Mobile 390 px, rendered in an iframe (the window couldn't be resized): the list is the default, one column per screen with dots, the details window stacked, no horizontal scroll. Screenshots were taken in the session, not committed.

Bugs found and fixed during the test: icon CSS (`<i>` → `<svg>`), a re-sort after a drop with a stale position, missing composer icons, body-level popover inputs without theme colours, personal tasks labelled «مهمة من مدير القسم» in the list (now «مهمة شخصية»).

**Not verified:**
- HEIC upload (no sample; stored as is, and it downloads instead of opening — only Safari can show it).
- Word / Excel upload.
- Comment attachments through the browser composer (the composer's FormData send with files was not exercised).
- Touch long-press drag on a real phone; the keyboard `e` shortcut.
- The «كل الفريق» and branch boards with real department data (they return 200; not checked card by card).
- The English UI beyond the column names.

**Noticed, not changed:** on the copy's first request, the lazy `EscalationService` run coincided with the sidebar ticket `COUNT` blocking for ~5 minutes (SQL timeout → one 500). It did not recur. Worth a separate look.

## 2026-10-12 (later) — Assign a task to several people

**Request:** «مش بقدر اعمل اساين للمهمه لاكتر من حد» — every assignment point took one person.

**Built:** «شخص» now means one OR several people; each gets their own copy in the same batch (the existing model — each person completes their own; one shared conversation).
- `ITaskRecipientResolver.ResolveAsync(sender, target, IReadOnlyCollection<string>? assigneeIds, branchId)` — Person validates EVERY id (active member of the sender's managed department; the sender may include themselves); any bad id → the whole request is refused.
- `Tasks/Create`: «شخص» is a checkbox list (`assigneeIds`; the old single `assigneeId` is still accepted). Hint «موظف أو أكتر من قسمك»; the success toast says «تم إرسال المهمة إلى N موظف».
- `QuickCreate` takes `assigneeIds` (department managers). Returns `id` = the caller's own copy (null when the task went only to others → the board shows a «اتبعتت لـ N شخص» toast instead of a card), `firstId` (for the composer's attachments), `recipients`.
- `QuickUpdate` field `assignees` (csv; `assignee` kept as an alias): **creator + department manager + a «شخص» task only** (team/branch batches keep their recipients). People added get a new copy (title, description, due, priority, cover, audit source, the creator's checklist items unticked) — or their earlier removed copy back; people taken off have their copy **archived** (never deleted) and leave the conversation (`GetParticipantsAsync` ignores archived copies unless the whole task is archived). Returns `id` = the copy to show if the requested one was taken off. Notifications to added people.
- Whole-task Archive now touches only live copies; restore brings back only the copies archived in that same step (latest `UpdatedAt`), so a removed person is never re-added by a restore.
- Details / tiles / CardData / batch progress ignore archived (removed) copies. `CanChangeAssignee` no longer requires a single copy.
- UI: the assignee picker (`TaskPickers.assignee`) is multi-select with initials + a hint; composer chip shows «عيّن لـ (N)»; quick edit «تغيير المسؤول» reloads the board after saving; details «المسؤولين +» uses `data-assignee-ids`.

**Files:** `Services/TaskRecipientResolver.cs`, `Controllers/TasksController.cs`, `Services/TaskBoardService.cs`, `Services/TaskConversationService.cs`, `Models/TasksViewModels.cs`, `Views/Tasks/Create.cshtml`, `Views/Tasks/_TaskCard.cshtml`, `Views/Tasks/_TaskScriptsConfig.cshtml`, `wwwroot/js/task-pickers.js`, `task-board.js`, `task-card.js`, `Resources/SharedResource.en.resx`. No schema change.

**Build:** 0 errors, 10 warnings (existing NuGet advisories).

**Verified** on a throwaway DB copy (deleted afterwards): QM composer → 2 people = 2 copies, 1 batch, 2 notifications, `id` null; QM + one other → QM's copy on the board; a supervisor (not a manager) → 403; an id outside the department → 403 and nothing created; change people (keep / drop / add) → dropped copy archived, new copy gets the creator's checklist item; dropped person's card leaves their board but they can still open it; comment no longer notifies them; archive + restore doesn't bring them back; adding them back un-archives their old copy; a recipient changing people → 403; the Create form with 2 people → 2 copies, 1 batch, redirect to Details; the picker in Chrome (6 people, checkboxes, hint).
**Not verified:** the quick-edit and details-window paths in the browser (same endpoint as the HTTP test).

**Also (same day):** the user's "timeout" on run was an SSMS window holding an uncommitted `AddTaskBoard.sql` transaction (2 nested `BEGIN TRANSACTION`, schema locks on 26 objects) — not a code issue. Resolved by the user; `AddTaskBoard` is now applied on the dev `BranchAuditDb`. Run the scripts with `sqlcmd -I -i` (or make sure `@@TRANCOUNT` is 0 in SSMS afterwards).

## 2026-10-13 — «إضافة بند» didn't add the item (task card checklist)

**Request:** on the Trello board, adding a checklist item («إضافة بند») to a task did nothing.

**Cause (from the code; not reproduced on a real DB):** the new-item box was a bare `<input>` saved **only** by a
`keydown` Enter handler. An item typed and then left (click outside, «إضافة بند» again) was dropped silently, and on
phones the Arabic keyboard's Enter arrives as a composing keydown (`isComposing` / key 229), which the handler
ignored. The server side (`TasksController.ChecklistAdd`) and the antiforgery header were fine.

**What was built:**
- `wwwroot/js/task-card.js` `addItem()`: the box is now a `<form data-new-item>` with an input + «إضافة» (submit)
  + «إلغاء». Saving runs on the form's `submit` event (button, Enter, the phone keyboard's «تم»); `enterkeyhint="done"`;
  empty text never posts; double-submit guarded; on an error the text stays, the box re-enables and the toast shows
  the server message. Esc / «إلغاء» close it. Still keeps the box open after each add (Trello style).
- `Views/Tasks/_TaskScriptsConfig.cshtml`: new string `add` («إضافة»); placeholder «بند جديد… (Enter للإضافة)» →
  «بند جديد…» (resx entry renamed accordingly in `SharedResource.en.resx`).

**Verification:** `node --check` OK; a headless Chromium test of `task-card.js` with a stubbed `TaskApi` posted the
item from the button and from Enter, skipped an empty submit, and kept the text + showed the error on a failed post.
`dotnet build` **not run** (no .NET SDK in that environment); not tried in the real app or on a phone.

## 2026-10-13 — Own columns on «مهامي» (Trello board phase 2a)

**Request:** make the board like Trello — the user adds their own columns instead of the three fixed ones. Agreed
with the user (option «أ» + all the proposals): columns are **per user, on «مهامي»**; every column has a **kind**
(لم تبدأ / جارية / منجزة = WorkTaskStatus) so completion, notifications, «مفتوحة» counts and escalation keep working;
the three defaults stay (renamable); add / reorder / delete; ≥ 1 column of every kind; delete moves the cards to a
column of the same kind; max 10; the «قائمة» view groups by the user's columns. Not asked for: colours, WIP limits,
shared boards (option «ب») — not built.

**Built:**
- **Domain/data:** `TaskColumn` (`UserId`, `Name?` (null = default name of the kind), `Kind`, `Position`, `IsActive`) +
  `WorkTask.ColumnId`. Migration `20261013120657_AddTaskColumns`, idempotent `sql/AddTaskColumns.sql` (after
  `AddTaskBoard.sql`, `sqlcmd -I` — filtered unique index `(UserId, Kind) WHERE Name IS NULL AND IsActive = 1` so two
  first requests can't both create the defaults). No data step. **Not applied anywhere.**
- **`Services/TaskColumnService` (`ITaskColumnService`) — the one place for columns:** `EnsureColumnsAsync` (lazy
  defaults), `Create` (end of board, max 10, name ≤ 60), `Rename`, `Move` (midpoint/renumber like cards; **pins every
  card to the column it shows in first**, so reordering never moves cards), `Delete` (needs another column of the same
  kind; cards → bottom of the target in their order, archived copies too; soft delete). `Resolve(columns, columnId,
  status)` = the card's column: its ColumnId if that's an active column of its status, else the first column of its
  status — so status changes made elsewhere (Complete, «إعادة فتح», audits) still land somewhere sensible.
- `TaskBoardService`: «مهامي» builds the user's columns (`TaskBoardColumn.Id/Key "c{id}"/KindName/CanDelete`); other
  boards unchanged (one column per status, key = status). `PlaceAsync(task, columnId, status, …)` orders inside the
  resolved column and sets `ColumnId`. Details: the assignee's column picker lists their own columns (`Columns`,
  `ColumnKey`; `StatusName` = the column name).
- `TasksController`: Move / QuickCreate take `columnId` (only the caller's own active column; status = its kind);
  new POST JSON `ColumnCreate` / `ColumnRename` / `ColumnMove` / `ColumnDelete`; `List` passes `TaskGroups` (open tasks
  by column) to `_MyWorkList`.
- UI (`Index.cshtml`, `task-board.js`, `task-card.js`, `task-pickers.js`, `task-board.css`): columns addressed by key;
  «إضافة عمود» tile (name + kind + hint); column menu: «نوع العمود: …», «تعديل الاسم» (also double-click the name),
  «تقديم/تأخير العمود», «حذف العمود» (popover: where the cards go); drag a column by its header (SortableJS);
  «نقل» popovers list the user's columns; «أرشفة كل المنجز» clears every «منجزة» column. 22 new English strings.

**Files:** Domain `Entities/TaskColumn.cs`, `Entities/WorkTask.cs`; Application `IApplicationDbContext.cs`;
Infrastructure `ApplicationDbContext.cs`, `Configurations/TaskBoardConfiguration.cs`, `WorkTaskConfiguration.cs`,
`Migrations/20261013120657_AddTaskColumns*`, snapshot; WebApi `Services/TaskColumnService.cs`, `TaskBoardService.cs`,
`Controllers/TasksController.cs`, `Models/TaskBoardViewModels.cs`, `TasksViewModels.cs`, `Program.cs`,
`Views/Tasks/Index.cshtml`, `_TaskCard.cshtml`, `_MyWorkList.cshtml`, `_TaskScriptsConfig.cshtml`,
`wwwroot/js/task-board.js`, `task-card.js`, `task-pickers.js`, `css/task-board.css`, `Resources/SharedResource.en.resx`;
`sql/AddTaskColumns.sql`.

**Build:** 0 errors, the 10 known ImageSharp NuGet warnings. `has-pending-model-changes`: clean.

**Verified (no SQL Server in that environment — its download is blocked):**
- A throwaway console harness on SQLite in-memory (real `ApplicationDbContext` + configurations, SQL Server-only
  filters stripped except the TaskColumns one) ran `TaskColumnService` + `TaskBoardService.PlaceAsync`: 27/27 checks —
  defaults created once and in order, the filtered unique index rejects a 2nd default, create/rename/move/delete rules
  (empty / 61-char names, unknown kind, max 10, other user → 404, last of a kind, target of another kind), cards placed
  and ordered in a custom column, stale ColumnId falls back, reordering keeps cards where they were (this caught a bug —
  fixed by pinning), delete moves cards (incl. the first column's fallback cards) to the target in order, soft delete,
  another user's tasks untouched.
- `task-board.js` in headless Chromium on a stub board (5 columns, stubbed `TaskApi`): header «مهمة جديدة» and a
  custom column's composer post the right `columnId`/status; «إضافة عمود» posts name + kind; rename updates the header;
  «تقديم العمود» posts the right neighbours and reorders the DOM; «حذف العمود» offers only same-kind columns; the «نقل»
  popover lists the given columns. `node --check` on the 3 JS files.

**Not verified:** the real app on SQL Server (the SQL script, the page rendering, drag & drop of cards/columns with a
real pointer or touch, the details window, the «قائمة» grouping, English UI, mobile layout of the new tile/menu).

## 2026-10-13 — Fix: column add/rename/move/delete gave «حدث خطأ»

- **Request:** adding or renaming a column on «مهامي» showed «حدث خطأ».
- **Cause:** the 2026-10-13 "Own columns" entry (and `current-state.md`) listed `ColumnCreate/ColumnRename/ColumnMove/ColumnDelete`, and `task-board.js` + `_TaskScriptsConfig` call them, but the actions were never added to `TasksController` → 404 → the generic error.
- **Built:** the four POST JSON actions (`[ValidateAntiForgeryToken]`, body `ColumnRequest {id, name, kind, beforeId, afterId, moveToId}`), thin wrappers over `ITaskColumnService` with the caller's own user id; errors → `{error}` with the service's status (400/404); success → `{id, name, kind}` (rename uses `name`).
- **Files:** `Controllers/TasksController.cs`.
- **Build:** 0 errors (warnings are only the existing ImageSharp NuGet advisories).
- **Not verified:** not run in the browser. Needs `sql/AddTaskColumns.sql` applied on the DB being used.

## 2026-10-13 — «مهمة جديدة» page redesigned to match the board

- **Request:** make `Tasks/Create` look like the «المهام» board.
- **Built:** layout of `docs/design/tasks/04` in the Raqib Espresso tokens: breadcrumb + `tb-title` heading; main side = title (large) + description (counter) + **live card preview** (a board column with a `tb-card` showing «عاجل» / «للفريق كله» / «كل الفروع» / branch labels, title, due chip, recipients' initials); sticky side panel = «مرسلة لـ» segmented tiles (radios `sr-only`), per-target field (people picker with initials, selected count and search when > 6; branch select; Team / AllBranches notes), due date (`min` = `AppClock.Today`), priority segmented «عادية» / «عاجلة» (`urgent` radios false/true), send / cancel. Stacks to one column under 1024px.
- **Unchanged:** POST action, field names, validation, `returnUrl` path. Attachments and «اطلب صورة عند تم التنفيذ» from the mockup are NOT built (no backend for them on Create).
- **Files:** `Views/Tasks/Create.cshtml`, `wwwroot/css/task-board.css` (`tn-*` section; the file is now also loaded by Create), `Resources/SharedResource.en.resx` (7 strings).
- **Build:** 0 errors. **Not verified:** not opened in a browser (light/dark, phone width, submit).
