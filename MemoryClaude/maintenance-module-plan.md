# BranchAudit — Maintenance module («الصيانة») — implementation plan

> **Status: ALL 5 PHASES BUILT, NOT VERIFIED (2026-10-06)** — phase 1: foundation + work orders (stages 1–5) +
> quotations + quotation approval; phase 2: after photos + invoices + branch confirmation + closing (stages 6–8);
> phase 3: branches & assets page (design C) + recurring failures + the shared metrics service (no migration);
> phase 4: maintenance home (design A) + settings page + monthly budget; phase 5: report page + CSV + print-to-PDF + «تقرير جاهز» notification.
> Build 0/0; migrations `AddMaintenanceFoundation` + `ExtendInvoicesForMaintenance` + `AddMaintenanceBudgetsAndSettingsLog` + `AddSlaComplianceTarget` generated, **not applied anywhere**;
> the app was not run. See the dated "Phase 1/2/3 built" sections at the end of this file — **the metric definitions
> and asset-status rules are in "2026-10-06 — Phase 3 built"**, the home's period switch in "Phase 4 built", the report rules + the **GO-LIVE CHECKLIST** in "Phase 5 built".
> First written 2026-10-06, then rewritten the same day after the user's decisions (section 5). Related earlier change:
> the **MaintenanceManager security fix** (2026-10-06, see `admin-resources.md`).
> When a phase is built, append its dated `##` section at the end of this file and update `current-state.md`.

## 0. Inputs and findings

**Designs:** `docs/design/maintenance/`, 6 PNGs, all dark theme at desktop width:
1. home A (command center)
2. home B (kanban)
3. home C (branches & assets)
4. work-order details
5. invoices + upload drawer
6. weekly/monthly report

- All three home variants already have the «صباح الخير» hero. Reading:
  - **home = A**
  - **B = the board view of «أوامر العمل»**
  - **C = the branches & assets page, without the hero** (needs confirmation, see 5.3)
- **No design exists for:**
  - the work-orders list (unless B is it)
  - «الموردون والفنيون» (suppliers & technicians)
  - asset create/edit
  - add quotation
  - "after" photo upload
  - branch-manager «تم الاستلام» (received)
  - **Operations Manager approval queue + history**
  - settings (SLA, budget, categories, VAT)
  - light theme and mobile for every screen

  These get built in the existing app style.
- **Sidebar label:** «الرئيسية» vs «لوحة الصيانة» → use «لوحة الصيانة».
- **Illustrative only:** design numbers, branch names and «ج.م» (see Decision 3).

**What exists in code (verified 2026-10-06):**
- `UserRole.MaintenanceManager = 5` and `OperationsManager = 4` both exist.
  - Since the security fix, MaintenanceManager has only `ViewTickets` + `ResolveTickets` and sees only tickets routed to the department it manages.
  - OperationsManager is still in `fullAdminRoles` (QM-equivalent).
- `Ticket.AssignedToDepartmentId` routes a ticket. The Handler is that department's manager (`CanResolveTicket`/`TicketHandlerService`). Only manual tickets can be routed today.
- `TicketStatus.InProgress` exists but nothing sets it.
- `Invoice` (TicketId required, Amount, ImageUrl images only, CreatedById) is created only by `TicketsController.Resolve`. It is listed read-only by `InvoicesController` (`ViewDashboard`).
- Infrastructure gaps:
  - no currency anywhere
  - no email/scheduler/Excel library
  - `Program.cs` doesn't run migrations → apply SQL from `sql/` by hand
  - `appsettings.json` points at production → every test needs a local DB copy (connection-string override)
- **Business-location mismatch (see 5.1):**
  - `AppClock` uses **Africa/Cairo**
  - `AppClock.FirstDayOfWeek` = Saturday
  - `PhoneLinks` turns `01XXXXXXXXX` into `wa.me/20…` (Egypt)

  These conflict with SAR currency.

## 1. Data model

Conventions:
- `BaseEntity`
- enums stored as strings, zero value = default + `HasDefaultValue` (rule 5)
- soft delete via `IsActive` (rule 6)
- user FKs as `string`, no navigation, `Restrict`
- `Name`/`NameEn`
- money as `decimal(18,2)`

### 1.1 Master data
- **`MaintenanceCategory`**:
  - fields: `Name`, `NameEn?`, `Icon` (lucide), `SortOrder`, `IsActive`
  - seeded in the migration: تبريد، ماكينات القهوة، نجارة ودهانات، كهرباء، معدات مطبخ، سباكة
  - separate from `TicketType` (the quality taxonomy)
- **`Supplier`**:
  - fields: `Name`, `NameEn?`, `Kind` (`External`=0 / `Internal`), `ContactName?`, `Phone?`, `VatNumber?`, `IsVatRegistered` (default true; false → VAT defaults to 0), `Notes?`, `IsActive`, `UserId?` (reserved, unused)
  - seed one «الفني الداخلي» (Internal)
  - SLA %, order count and spend are **computed**
- **`Asset`**:
  - fields: `BranchId`, `Code` (unique), `Name`, `NameEn?`, `CategoryId`, `PurchaseYear?`, `Status` (`Good`=0 «سليم» / `NeedsFollowUp` / `Critical` / `Retired`, stored and set by hand), `WarrantyUntil?`, `ReplacementCost?`, `Notes?`, `IsActive`
  - `Code` = `AS-{Branch.Code}-{NNN}`
  - **Computed, not stored:** failures in the last 12 months (non-cancelled work orders on the asset) and repair cost (Approved + Paid invoice totals of those work orders)
- **`MaintenanceSlaRule`**: `Priority` (unique), `ResolutionHours`, seeded.
- **`MaintenanceBudget`** (phase 4): `Year`, `Month`, `Amount`, `BranchId?`. Unique `(Year, Month, BranchId)`.
- **Settings (Decision 3):**
  - currency: `appsettings` `Company:Currency` = `{ "SymbolAr": "ر.س", "CodeEn": "SAR" }`. Never hard-coded in views; formatting goes through one `Money` helper.
  - VAT rate: `CompanySettings.VatRatePercent` (new column, default 15), editable without a redeploy (see 5.2).

### 1.2 `WorkOrder` (1:1 with `Ticket`)

| Field | Notes |
|---|---|
| `TicketId` | required, unique; the display number is the ticket number (#1187) |
| `Title`, `CategoryId?` (required from Assessment on), `AssetId?` (same branch, checked server-side) | |
| `Priority` | `Normal`=0 / `Low` / `High` / `Urgent`; initial value mapped from `Severity` |
| `Stage` | see 2.1 |
| `IsOnHold`, `OnHoldReason?`, `OnHoldUntil?` | «بانتظار قطع غيار» — a flag inside Execution, not a stage |
| `SlaHours`, `SlaDueAt` | snapshot; recomputed only when the priority changes |
| `AssessedByText?`/`AssessedById?`, `AssessedAt?`, `AssessmentNotes?` | |
| `ExecutorSupplierId?` | from the approved quotation, or set directly |
| `ExecutionStartedAt?`, `ExecutionCompletedAt?` | completion stops the SLA clock |
| `NoCost`, `NoCostReason?` | |
| `SubmittedToBranchAt?` | stage 6 done |
| `BranchConfirmedAt?`, `BranchConfirmedById?` | «تم الاستلام» |
| `ClosedAt?`, `ClosedById?`, `ClosedByRole?` | QualityManager / OperationsManager |
| `CancelledAt?`, `CancelledById?`, `CancelReason?` | soft cancel |

- **`WorkOrderStageLog`**: `WorkOrderId`, `Stage`, `Action` (Advanced / Rejected / Reopened / Cancelled…), `ActorUserId`, **`ActorRole`**, `At`, `Notes?`. It feeds the timeline and the "who closed it, in which role" record.
- **`WorkOrderAttachment`**: `WorkOrderId`, `Kind` (`After`=0 / `Before` / `Other`), `FileUrl`, `UploadedById`, `UploadedAt`.
  - Before panel = the ticket's `Creation` attachments + `Before` attachments.
  - After photos (≥1 mandatory) are also added as `TicketAttachment(Resolution)` with the same URL when the work order is submitted to the branch.

### 1.3 `Quotation` (Decision 2)
- Fields: `WorkOrderId`, `SupplierId`, `Description`, `PreTaxAmount`, `VatAmount`, `Total`, `WarrantyMonths?`, `FileUrl?`, `Status`.
- Status values: `Collected`=0 / `Nominated` / `Approved` / `Rejected` / `NotSelected`.
- Plus `DecisionReason?`, `DecidedById?`, `DecidedAt?`.
- Rules:
  - The MaintenanceManager collects quotations and **nominates one**.
  - The OperationsManager approves (the other quotations → `NotSelected`) or rejects it with a mandatory reason. On rejection the work order goes back to stage Quotation; the MaintenanceManager nominates another quotation or collects new ones.
  - At most one quotation is Nominated or Approved per work order (filtered unique index + server check).
  - Rejected quotations are kept and shown greyed out.

### 1.4 `Invoice` — extend the existing table
- **Columns:**
  - `TicketId` → nullable
  - `WorkOrderId?`
  - `BranchId` (backfilled from Tickets)
  - `CategoryId?`
  - `SupplierId?` / `SupplierNameText?`
  - `Number?` (unique per supplier: filtered unique `(SupplierId, Number)` on the normalized number; an unregistered supplier is checked in code)
  - `InvoiceDate`
  - `PreTaxAmount?`, `VatAmount?`; `Amount` = total
  - `ImageUrl` (now PDF or image)
  - `Status` (`Pending`=0 / `Approved` / `Rejected` / `Paid`)
  - `Source` (`Maintenance`=0 / `TicketResolution`)
  - `VariancePercent?`, `VarianceReason?`
  - `PaidAt?`, `PaidById?`, `PaymentReference?`
- **VAT (Decision 3):**
  - VAT = PreTax × `VatRatePercent` (15), calculated in the drawer, editable.
  - **0 is allowed** (defaults to 0 when `Supplier.IsVatRegistered = false`).
  - The server checks Total = PreTax + VAT.
  - ZATCA e-invoice QR validation is **out of scope**.
- **Approval (Decision 2):**
  - The MaintenanceManager reviews and submits (Pending).
  - The **OperationsManager** approves or rejects (reason mandatory). A rejected invoice goes back to the MaintenanceManager, who corrects and **resubmits the same row** (→ Pending; the log keeps every version's amount).
  - **Paid → OperationsManager only.**
  - No threshold anywhere.
- **Variance:** Σ non-rejected invoice totals on the work order vs the approved quotation `Total`.
  - Any positive variance shows a warning.
  - **> 10% needs a mandatory reason**, shown prominently to the OperationsManager in the approval screen.
  - With no approved quotation the variance is "n/a" and the invoice is flagged.
- No-ticket invoices are allowed and flagged («بدون تذكرة»). They still go through OperationsManager approval.

### 1.5 `MaintenanceApprovalLog` (Decision 2: every approval/payment step)
- Fields: `EntityType` (Quotation / Invoice), `EntityId`, `WorkOrderId?`, `Action` (Nominated / Submitted / Resubmitted / Approved / Rejected / Paid), `Amount` (snapshot of `Total` at that moment), `Reason?`, `ActorUserId`, `ActorRole`, `At`.
- Append-only. Used for the history tab and the report.

### 1.6 Recurring failures
- An asset with ≥3 non-cancelled work orders in 90 days (configurable).
- «استبدال؟» = a link to the asset.

## 2. Lifecycle and roles

### 2.1 Stages and the stage → TicketStatus mapping (Decision 1)

| # | `WorkOrderStage` | Who acts | Ticket.Status |
|---|---|---|---|
| 1 | `TicketReceived` | auto when routed to the maintenance department | `Open` |
| 2 | `Assessment` | MaintenanceManager | `InProgress` |
| 3 | `Quotation` (collect + nominate) | MaintenanceManager | `InProgress` |
| 4 | `QuoteApproval` | **OperationsManager** approves / rejects → back to 3 | `InProgress` |
| 5 | `Execution` (+ on-hold flag) | MaintenanceManager | `InProgress` |
| 6 | `Completion` (after photos + invoice submitted, or «بدون تكلفة») | MaintenanceManager → «إرسال للفرع» | → `Resolved` |
| 7 | `BranchConfirmation` | **BranchManager of that branch**: «تم الاستلام» → 8, or reject (reason) → 5 + `Reopened` | `Resolved` |
| 8 | `Closure` | **QualityManager or OperationsManager**, whoever acts first: close → `Closed`, or reopen (reason) → 5 + `Reopened` | `Resolved` |
| — | `Closed` (terminal) | | `Closed` |

- **No new TicketStatus value.** Stages 7 and 8 both map to `Resolved`; lists tell them apart with `WorkOrder.Stage` («بانتظار تأكيد الفرع» vs «بانتظار الإغلاق»).
- **Why not a new status:** `TicketStatus` is read in many places:
  - open counts (`!= Closed && != Rejected`)
  - `IsOverdue`
  - the QM «بانتظار قرارك» list (`== Resolved`)
  - `MyWorkService` (excludes Resolved)
  - BranchHome's week bar (Resolved logs)
  - labels/badges/CSS in 3 views + resx

  A new value would touch all of them and mean nothing for non-maintenance tickets. Keeping `Resolved` leaves every existing count correct; only the two lists that need the split read the work order.
- The design's 8-dot timeline stays as is: dot 8 «إغلاق» is pending during `Closure` and ticked when `Closed`.

**Server-side enforcement (policies + state checks):**
- `TicketsController.Approve` / `Reopen` (`ValidateTickets` = QualityManager + OperationsManager — MaintenanceManager already removed): if the ticket has an active work order, require `Stage == Closure`, otherwise refuse («لازم تأكيد استلام الفرع الأول»). A close attempt before branch confirmation is rejected. Closure writes `ClosedById`, `ClosedByRole`, a `WorkOrderStageLog` row (ActorRole), and the usual `TicketStatusLog`.
- **Kept** (replaces the earlier proposal to disable it): QM/Ops approve/reopen on maintenance tickets, restricted to stage 8.
- `WorkOrders/ConfirmReceipt` + `RejectReceipt`: policy `ConfirmMaintenanceWork` (**BranchManager only**) + `IBranchAccessService` on the ticket's branch + `Stage == BranchConfirmation`. Reject needs a reason.
- `CanResolveTicket`, `TicketHandlerService` and `MyWorkService` return "not resolvable" for tickets with an active work order (keep the three in sync), so «حل التذكرة» never applies to them.
- The QM dashboard «بانتظار قرارك» and the closure lists show work-order tickets only at stage 8.
- **The MaintenanceManager is never in** `ConfirmMaintenanceWork`, `ValidateTickets` or `ApproveMaintenanceSpend`.
- Closure also requires that no invoice on the work order is `Pending` or `Rejected` without a resubmission (all Approved/Paid, or `NoCost`) — see 5.2. Payment can happen after closure.
- **Notifications** (`NotificationEntityType.WorkOrder = 4`, appended):
  - MaintenanceManager: on a new maintenance ticket, a rejected quotation/invoice, a branch rejection or a reopen
  - OperationsManager: on a nominated quotation or a submitted invoice
  - BranchManager: at stage 7
  - QualityManager + OperationsManager: at stage 8

### 2.2 Policies (to add when building; SystemAdmin and CEO get no write policy)

| Policy | Roles | Gates |
|---|---|---|
| `ViewMaintenance` | MaintenanceManager, OperationsManager (+ QM/CEO? → 5.3) | read-only maintenance screens |
| `ManageMaintenance` | MaintenanceManager | stages 2–6, assets, suppliers, categories, collect/nominate quotations, submit/resubmit invoices |
| `ApproveMaintenanceSpend` | **OperationsManager only** → *2026-10-07: OperationsManager **or** QualityManager* | approve/reject quotations and invoices, approval queue (mark paid + VAT/settings/budget → `ManageMaintenanceFinance`, Ops only, 2026-10-07) |
| `ConfirmMaintenanceWork` | BranchManager (+ branch access per request) | stage 7 |
| `ValidateTickets` (existing) | QualityManager, OperationsManager | stage 8 close/reopen (+ the state check) |
| `ManageMaintenanceSettings` | MaintenanceManager | SLA rules, budget, categories |

**Operations Manager = the existing `OperationsManager` role** (recommendation; awaiting confirmation):
- The role already exists, with its label «مدير التشغيل», a landing page, and a role-mapped department «التشغيل» as a member only.
- Department-manager based approval is **not** recommended:
  - departments exist for ticket routing;
  - BranchManagers are members of «التشغيل» too;
  - approval rights would silently follow whoever manages a department;
  - a role policy can't express "manages department X".
- **Caveat:** OperationsManager still has QM-level admin rights. Narrowing it like the MaintenanceManager fix is a separate decision (5.3).

### 2.3 SLA
- Per priority (`MaintenanceSlaRule`, seeded).
- The clock runs from work-order creation to `ExecutionCompletedAt`.
- Calendar hours.
- `SlaDueAt` is a snapshot.
- Hours and the pause rule → 5.3.

### 2.4 Weekly/monthly report delivery
- An in-app «تقرير الصيانة جاهز» notification created lazily (idempotent) on the first request after the period starts.
- Email later, when an SMTP account exists (external cron → a secret-keyed endpoint).

## 3. Phases

Every phase:
- build 0/0
- `has-pending-model-changes` clean
- read each migration
- SQL to `sql/`, applied by hand
- resx
- light/dark + 390px
- docs
- tests only on a local DB copy

**Phase 1 — foundation**
- Migration `AddMaintenanceFoundation`:
  - categories (seed), suppliers (seed), assets, SLA rules (seed), work orders, stage logs, attachments, quotations, `MaintenanceApprovalLogs`
  - `Departments.IsMaintenance`
  - `CompanySettings.VatRatePercent` (default 15)
- Policies above.
- `WorkOrderService` is the single place for transitions and ticket mapping, including routing (`TicketsController.Create` + a new «تحويل للصيانة»).
- Controllers: `WorkOrdersController` (list + `?view=board`, Details, stage POSTs, quotations: add/nominate), `SuppliersController`, `AssetsController` (create/edit), `MaintenanceCategoriesController`.
- **`MaintenanceApprovalsController` (OperationsManager queue)** for quotations: pending + history. **No design.**
- Sidebar group «الصيانة»; MaintenanceManager landing page → work orders.
- Tests:
  - routing → work order + notification
  - stages 1→5
  - nominate → Ops approve/reject → renominate
  - the MaintenanceManager's POST to approve → AccessDenied
  - forged asset from another branch → rejected
  - SystemAdmin/CEO denied

**Phase 2 — invoices + completion + confirmation + closure** (release together with phase 1)
- Migration `ExtendInvoicesForMaintenance` (alters a live table — test the SQL on a copy; legacy backfill → 5.3).
- Invoices list (KPIs, tabs, filters) + upload drawer (VAT auto-calculated and editable, variance reason > 10%, PDF).
- Approval queue gains invoices, «مدفوعة» and history.
- Stage 6 submit, `ConfirmReceipt`/`RejectReceipt`, the `Approve`/`Reopen` stage-8 guard + `ClosedByRole`, the `CanResolveTicket` guard, BranchHome «تأكيد استلام» item, Tickets/Details progress strip, notifications.
- Tests:
  - close before confirmation → refused
  - BranchManager reject → stage 5 + Reopened
  - Ops close and QM close each work; the second attempt → refused (already Closed)
  - MaintenanceManager close/confirm → AccessDenied
  - duplicate invoice number per supplier
  - VAT 15% / editable / 0
  - variance 12% without a reason → refused
  - resubmit after rejection
  - paid only by Ops
  - every step has an approval-log row

**Phase 3 — branches & assets page (design C) + recurring failures.** No migration.

**Phase 4 — maintenance home (design A) + settings**
- Migration `AddMaintenanceBudgets`.
- SLA/budget/category settings; VAT rate (Ops).

**Phase 5 — reports**
- QuestPDF + CSV («Excel»).
- Branch report.
- Lazy "report ready" notification.

## 4. Implied data we don't have (do not fake)

- Preventive maintenance (tab «الصيانة الدورية», «صيانة دورية متأخرة») → hidden.
- The 60%-of-replacement rule → only when `ReplacementCost` is set.
- Warranty and parts-arrival date → only when filled.
- Technician accounts → none in v1.
- Every history / trend / delta before go-live → «لا توجد بيانات كافية».
- Budget → hidden until entered.
- Asset codes → need `Branch.Code`.
- «توصيات» → fixed rules only.
- SLA/repair targets → appsettings.
- Legacy invoices → «غير مصنف».

## 5. Decisions

### 5.1 Decided 2026-10-06 (by the user)

1. **Closing a maintenance ticket:**
   - After stage 6 the branch's BranchManager **must** confirm «تم الاستلام», or reject with a reason → back to execution, ticket Reopened.
   - Then the QualityManager **or** the OperationsManager (either one, first to act) closes, or reopens with a reason → execution.
   - The MaintenanceManager can never confirm, close or reopen.
   - Server-side enforcement; closure logs who and which role.
   - Implemented in the plan as stages 7 `BranchConfirmation` + 8 `Closure`, both `Resolved`, distinguished by `WorkOrder.Stage` (2.1).
   - The earlier proposal to disable QM approve/reopen for maintenance tickets is **withdrawn**.
2. **Approvals, no threshold:** *(changed 2026-10-07 by the user — approver = QualityManager **or** OperationsManager)*
   - ~~The OperationsManager approves/rejects~~ **2026-10-07:** the OperationsManager **or** the QualityManager approves/rejects (reason mandatory) **every** quotation and invoice — whoever acts first; one decision is enough, the other is refused («تم اتخاذ القرار بالفعل — اعتمده/رفضه: name · role»).
   - Only the OperationsManager marks invoices paid and edits settings/budget (`ManageMaintenanceFinance`).
   - The MaintenanceManager only collects, nominates and submits.
   - Rejected quotation → renominate or collect new quotes; rejected invoice → correct and resubmit.
   - Variance > 10% needs a reason, shown to Ops.
   - Every step is logged (`MaintenanceApprovalLog`).
   - Ops needs an approval queue + history screen — **no design yet**.
   - The approval-limit setting is removed.
3. **Currency and VAT:**
   - Saudi Riyal only: «ر.س» / "SAR", from settings, never hard-coded.
   - Replace every «ج.م» from the designs.
   - VAT defaults to 15%, auto-calculated from the pre-tax amount, editable, 0 allowed; the rate is stored in settings.
4. **Security fix (built 2026-10-06):** MaintenanceManager removed from every non-maintenance policy — see `admin-resources.md`.
5. **Operations Manager = the existing `OperationsManager` role.** A new `ApproveMaintenanceSpend` policy is held **only** by it *(2026-10-07: QualityManager added to `ApproveMaintenanceSpend`; paid + settings/budget moved to the new Ops-only `ManageMaintenanceFinance`)*. Narrowing OperationsManager's other (QM-level) rights is **deferred**.
6. **`ViewMaintenance` audience:** MaintenanceManager, OperationsManager, **QualityManager and CEO** (CEO read-only — no maintenance write policy).
7. **Designs:** A = maintenance home, B = the work-orders board, C = the branches & assets page.
8. **SLA:** calendar hours, **no pause** while waiting for parts. Urgent 24 / High 48 / Normal 72 / Low 168. Stored in a settings table (`MaintenanceSettings`). Each work order keeps the due time it was given (snapshot; changing the settings never moves an existing work order's deadline).
9. **No quotation:** internal-technician work with no quotation is allowed **only as «بدون تكلفة»**. Any invoice requires an approved quotation.
10. **Branch with no active BranchManager:** stage 7 is **blocked**, and the OperationsManager and QualityManager are warned (to assign a manager). No on-behalf confirmation.
11. **Old invoices from the resolve form:** treated as **Approved**, kept **out of the approval queue**, still **markable as Paid** (phase 2: backfill `Status = Approved`, `Source = TicketResolution`).
12. **Canonical maintenance department = «الصيانة»** (`Departments.IsMaintenance = 1`, set by the `AddMaintenanceFoundation` data step by name). «فريق الصيانة» is retired **by hand** with the checklist in 5.4 — Claude does not run it.
13. **All the "safe to accept" recommendations in 5.2 are accepted as listed** (2026-10-06).

### 5.2 Accepted 2026-10-06 (were "safe to accept the recommendation")

- Weekly report: in-app notification now, email later (2.4).
- Invoices: extend the existing table, not a new one (1.4).
- Asset code fallback `AS-B{BranchId}-NNN` when `Branch.Code` is empty; add `WarrantyUntil`/`ReplacementCost` now.
- Recurring failures: ≥3 work orders on one asset in 90 days.
- «Excel» = CSV with UTF-8 BOM first.
- Release phases 1 and 2 together.
- Closure requires all of the work order's invoices to be Approved/Paid (or `NoCost`); payment may come later.
- «تحويل للصيانة» allowed for QM, Ops and the ticket's BranchManager. The MaintenanceManager can't see unrouted tickets anymore.
- VAT rate edited by the OperationsManager (`ApproveMaintenanceSpend`); currency is fixed in appsettings.
- 4 priorities with the mapping from severity; «بانتظار قطع غيار» = on-hold flag.

Note on the last two bullets: phase 1 stores the VAT rate **and** the currency in the `MaintenanceSettings` table (the user's
phase-1 request said "maintenance settings (SLA hours, VAT rate default 15%, currency symbol)"), not in
`CompanySettings.VatRatePercent` / appsettings `Company:Currency` as 1.1 above says. Editing the VAT rate stays an
OperationsManager action when the settings screen is built (phase 4).

### 5.3 Still open

- **Business location** — deliberately parked by the user on 2026-10-06 ("ignore for now, change nothing"): SAR implies
  Saudi Arabia, but `AppClock` uses Cairo time, the week starts on Saturday, and WhatsApp links use +20. If Saudi, a separate
  fix: `Asia/Riyadh`, week start Sunday, +966.
- Narrowing OperationsManager's QM-level rights — deferred (decision 5), not forgotten.

### 5.4 Manual checklist — retiring «فريق الصيانة» (for the user; Claude does not run this)

*Rewritten 2026-10-07* (department flags + «إنشاء أوامر العمل الناقصة»). Older text said re-routed tickets get no work order —
no longer true: open ones get one through the backfill (step 6).

Background: tickets are routed to a department, and only the department's **manager** (`AspNetUsers.ManagedDepartmentId`) is the
Handler. A work order is created when a ticket is **created** with the department flagged «قسم صيانة» (`IsMaintenance = 1`);
tickets that reached the maintenance team any other way are picked up later by «إنشاء أوامر العمل الناقصة». Do every step on a
**DB copy first**, then on production in one sitting (steps 3–5 back to back). Prerequisite: all five maintenance SQL scripts
applied (`AddMaintenanceFoundation` … `AddDepartmentSystemFlags`).

1. **Take stock** (read-only) — note the two department **Ids**, everything below uses Ids, not names:
   ```sql
   SELECT Id, N'[' + Name + N']' AS Name, IsActive, IsMaintenance, IsOperations, IsQuality FROM Departments ORDER BY Id;
   SELECT Id, FullName, IsActive, DepartmentId, ManagedDepartmentId FROM AspNetUsers
    WHERE ManagedDepartmentId IS NOT NULL OR DepartmentId IS NOT NULL ORDER BY ManagedDepartmentId;
   SELECT AssignedToDepartmentId, Status, COUNT(*) AS Tickets FROM Tickets
    WHERE AssignedToDepartmentId IS NOT NULL GROUP BY AssignedToDepartmentId, Status ORDER BY AssignedToDepartmentId, Status;
   ```
2. **Mark the canonical department:** Departments → Edit «الصيانة» → «دور القسم في النظام» = «قسم صيانة» → save (skip if the
   list already shows the «قسم صيانة» badge on it). If «الصيانة» doesn't exist, create it on the same screen with that role.
   If the save is rejected because another department holds «قسم صيانة», set that one to «عادي» first. «فريق الصيانة» must stay
   «عادي». The same screen sets «قسم تشغيل» / «قسم جودة» if the warning banner asks for them.
3. **Move the manager:** Edit «فريق الصيانة» → «مدير القسم» = «-- بدون مدير --» → save (the «الصيانة» dropdown hides anyone
   who already manages another department). Then Edit «الصيانة» → «مدير القسم» = the MaintenanceManager → save. From now on the
   MaintenanceManager sees «الصيانة» tickets and no longer sees «فريق الصيانة» tickets — so do step 4 right away.
4. **Re-route the still-open tickets** of «فريق الصيانة» to «الصيانة» (closed/rejected stay as history). Put in the Ids from step 1:
   ```sql
   DECLARE @old int = /* Id of فريق الصيانة */, @new int = /* Id of الصيانة */;
   BEGIN TRANSACTION;
   UPDATE Tickets SET AssignedToDepartmentId = @new
    WHERE AssignedToDepartmentId = @old AND Status NOT IN (N'Closed', N'Rejected');
   SELECT @@ROWCOUNT AS ReRouted;   -- compare with step 1's counts, then COMMIT (or ROLLBACK)
   -- COMMIT;
   ```
5. **Members:** the save in step 2 already re-pointed MaintenanceManager members to «الصيانة». Re-check step 1's second query; if
   anyone still has `DepartmentId` = «فريق الصيانة», run `sql/SyncEmployeeDepartmentsByRole.sql` (maps by role → flag).
6. **Work orders for the open tickets:** as QM or OperationsManager open «أوامر العمل» → «إنشاء أوامر العمل الناقصة»
   (`/WorkOrders/Backfill`). Review the preview (Open / InProgress / Reopened tickets on «الصيانة» without a work order — Resolved
   ones are not included and finish on the old approve flow), tick the confirmation and confirm. Each gets a stage-1 work order
   marked «منشأ لاحقًا», SLA counted from that moment; the MaintenanceManager is notified.
7. **Deactivate, don't delete:** Edit «فريق الصيانة» → «غير نشط». Old tickets still reference it (FK), so it must never be
   deleted. Check that a BranchManager's «تذكرة جديدة» form no longer offers it, that the Departments page and the maintenance
   home show no warning banner, and re-run step 1: no open tickets and no manager left on «فريق الصيانة».

## 2026-10-06 — Phase 1 built (foundation + work orders stages 1–5 + quotations + quotation approval) — NOT VERIFIED

**Request:** record the final decisions (section 5 above), then build phase 1. Business location / Saudi time zone / week
start / WhatsApp: explicitly **not touched**. Mid-task the user also asked for sidebar links to the new pages (done, below).

**Status:** `dotnet build` 0 errors / 0 warnings; `has-pending-model-changes` clean. **Nothing applied to any database, the
app was not run** (`appsettings.json` points at production). Everything below is unverified until the smoke tests at the
end of this section are run on a local DB copy.

### Data — migration `20261006161124_AddMaintenanceFoundation`
- `Departments.IsMaintenance` (`bit NOT NULL DEFAULT 0`). Hand-added data step at the end of `Up`:
  `EXEC(N'UPDATE [Departments] SET [IsMaintenance] = 1 WHERE [Name] = N''الصيانة''')` — by name, no-op if missing.
- New tables:
  - `MaintenanceCategories` — 6 seeded: تبريد، ماكينات القهوة، نجارة ودهانات، كهرباء، معدات مطبخ، سباكة
  - `Suppliers` — seeded `Id 1` «الفني الداخلي» (Internal, not VAT-registered)
  - `Assets`
  - `MaintenanceSettings` — one seeded row `Id 1`: SLA 24/48/72/168, VAT 15.00, «ر.س»/"SAR"
  - `WorkOrders` — unique `TicketId`
  - `WorkOrderStageLogs`
  - `Quotations` — filtered unique `IX_Quotations_WorkOrderId_Live` on `WorkOrderId WHERE Status IN ('Nominated','Approved')`
  - `MaintenanceApprovalLogs` — polymorphic `EntityId` (no FK to the entity); `WorkOrderId` is informational, no FK
- Enums (strings, zero value = default): `WorkOrderStage` (TicketReceived=0 … Closure=7, Closed=8), `WorkOrderPriority`
  (Normal=0, Low, High, Urgent), `SupplierKind`, `AssetStatus`, `QuotationStatus` (Collected=0, Nominated, Approved, Rejected,
  NotSelected), `MaintenanceApprovalEntity`, `MaintenanceApprovalAction`. `NotificationEntityType.WorkOrder = 4` (appended).
- Idempotent SQL: **`sql/AddMaintenanceFoundation.sql`**. Not applied.

**Deviations from sections 1–3 of this plan (on purpose):**
- SLA hours + VAT rate + currency live in **one `MaintenanceSettings` row**. They are not in `MaintenanceSlaRule`, `CompanySettings.VatRatePercent` or appsettings `Company:Currency`, because the phase-1 spec asked for one settings table.
- `WorkOrderStageLog` stores **`FromStage`/`ToStage`** (+ role, notes) instead of an `Action` column. A same-stage row (From = To) records «بدء التنفيذ» or a waiting-for-parts toggle.
- `Quotation.WarrantyText` (free text) instead of `WarrantyMonths`. Amounts = `PreTaxAmount` + `VatAmount` + `Total`. VAT is computed **server-side** (rate from settings, 0 for a non-VAT-registered supplier) and is not editable in phase 1.
- `Supplier` has Name, Kind, Phone, IsVatRegistered, Notes and IsActive (the user's field list). There is no NameEn, ContactName, VatNumber or UserId.
- `Asset` has no `NameEn`. Its code is typed, or generated as `AS-{Branch.Code}-NNN` / `AS-B{BranchId}-NNN`.
- `WorkOrder` has only the phase-1 columns. The stage 6–8 columns (`SubmittedToBranchAt`, `BranchConfirmed*`, `Closed*`, `ExecutionCompletedAt`, cancel fields) and `WorkOrderAttachment` come with phase 2's migration.
- **No `MaintenanceCategoriesController`.** Categories are seeded only; their admin screen moves to phase 4 (settings).
- **No «تحويل للصيانة» action.** Work orders are created only from the existing routing path (`TicketsController.Create` with a maintenance department). Tickets already routed to a maintenance department before this keep the old flow (no work order).

### Authorization
- `Policies.ViewMaintenance` = MaintenanceManager, OperationsManager, QualityManager, CEO. They are listed role by role in `Program.cs`, not through `fullAdminRoles`.
- `Policies.ManageWorkOrders` = MaintenanceManager. `Policies.ApproveMaintenanceSpend` = **OperationsManager only**.
- Scope: `IWorkOrderService.ScopedAsync()`.
  - Full-access roles (QM/Ops/CEO via `BranchAccessService`) see all work orders.
  - Everyone else sees only work orders on tickets routed to the department they manage (`ManagedDepartmentId`) or on branches in their scope.
  - Every POST loads the work order through this scope (→ 404 outside it) and re-checks the stage.
- Assets: an asset picked during assessment must be active and on the **ticket's branch** (server check).

### Code
- `WebApi/Services/WorkOrderService.cs` (`IWorkOrderService`):
  - `AttachIfMaintenanceAsync` — stage-1 work order + log. Priority comes from severity (High→High, Medium→Normal, Low→Low); the SLA is a snapshot.
  - `ScopedAsync`
  - `Move` — stage log; from stage 2 on, the ticket → `InProgress` with a `TicketStatusLog` row.
  - `LogInStage`
  - Notifications: all active OperationsManagers on nomination; the ticket's handler(s) on approve/reject.
  - Stored texts (logs, notifications, default title) are literal Arabic (rule 11).
- `WebApi/Services/MaintenanceSettingsService.cs`:
  - `IMaintenanceSettingsService` — the settings row, or defaults if it's missing.
  - `MaintenanceText` — stage/priority/status labels and tones; `Money()` = «3,200 ر.س» / "SAR 3,200" from settings; `Sla()` = «متبقي …» / «متأخرة … عن الـSLA», stopped from stage 6 on.
- `WorkOrdersController` (`ViewMaintenance`):
  - `Index` — filters `stage`, `branchId`, `priority`, `overdue`; KPI row (open / overdue / awaiting approval / in execution); sorted Urgent→Low, then `SlaDueAt`.
  - `Details`
  - POSTs (`ManageWorkOrders`):
    - `StartAssessment` (1→2)
    - `CompleteAssessment` (2→3): title; category required; asset optional, same branch; priority (a change recomputes the SLA from creation); notes required
    - `AddQuotation` (stage 3; optional image/PDF)
    - `Nominate` (3→4; approval log `Nominated`; notifies Ops)
    - `MarkNoCost` (3→5; internal supplier only; other quotations → NotSelected; stage 4 shown as skipped)
    - `StartExecution`
    - `SetWaitingForParts` (no SLA pause)
- `MaintenanceApprovalsController` (`ApproveMaintenanceSpend`):
  - `Index` — pending nominated quotations + the last 50 approval-log rows.
  - `Approve` — quotation → Approved, others → NotSelected, executor = supplier, 4→5.
  - `Reject` — reason required, quotation → Rejected, 4→3.
  - Approve and Reject both log and notify, and take an optional local `returnUrl` (used from WorkOrders/Details).
- `AssetsController`, `SuppliersController` (`ManageWorkOrders`): Index + Create (GET/POST) + Edit (GET) + Update (POST), in the Departments page's style; soft delete via status.
- `TicketsController`:
  - `Create` calls `AttachIfMaintenanceAsync` before its single `SaveChangesAsync`.
  - `Index`/`Details` set `CanResolve = false` when the ticket has a work order.
  - **`Resolve` refuses** such a ticket (toast).
  - `TicketDetailsViewModel.WorkOrderId` + a banner with «فتح أمر العمل» in `Views/Tickets/Details.cshtml` (the link shows only for ViewMaintenance roles).
  - Nothing else in the ticket flow changed.
- Sidebar (`_Layout`):
  - QM/Ops block gets a «الصيانة» section. Ops: «اعتماد الصيانة» (pending-count badge from `SidebarData.PendingMaintenanceApprovals`), then «أوامر العمل». QM: «أوامر العمل».
  - CEO: «أوامر العمل».
  - MaintenanceManager: «أوامر العمل», «الأصول والمعدات», «الموردون والفنيون», plus its existing التذاكر/المهام.
- `RoleLandingPage`: MaintenanceManager → `WorkOrders/Index` (was `Tickets/Index`). `EntityLinks` + the bell icon handle `NotificationEntityType.WorkOrder`.
- Views:
  - `WorkOrders/Index`
  - `WorkOrders/Details` (design 4): header chips, info card, «قبل» photos (the ticket's creation photos), quotations with add/nominate/approve/reject, a «الخطوة التالية» card, and the 8-stage timeline (stages 6–8 shown but inert)
  - `MaintenanceApprovals/Index`
  - `Assets/{Index,Create,Edit,_AssetForm}`
  - `Suppliers/{Index,Create,Edit,_SupplierForm}`
- Hidden on purpose (no data yet): invoice card, «بعد» photos, hero/greeting, budget, trends, preventive maintenance, kanban board, the «القاعدة» banner. No «ج.م» anywhere — money only goes through `MaintenanceText.Money`.
- `Resources/SharedResource.en.resx`: 201 keys appended; the rest of the file is byte-identical.

### Not built in phase 1 / known gaps
- Stages 6–8, invoices, after-photos, branch confirmation and the closure guard on `Approve`/`Reopen` → phase 2. A work order can't get past Execution yet, so its ticket stays `InProgress`.
- `MyWorkService`/`TicketHandlerService`/`BranchHomeService` were **not** changed. The MaintenanceManager still sees maintenance tickets in «مهامي», linking to Tickets/Details, which now shows the work-order banner. Resolving is blocked server-side regardless.
- The Departments admin screen can't set `IsMaintenance`; only the migration's data step sets it.
- No category admin screen and no settings screen. SLA/VAT/currency are edited in the DB until phase 4.
- A branch with no BranchManager (decision 10) only matters at stage 7 → phase 2.

### Applying it (by hand, on a DB copy first)
```
dotnet ef migrations script 20261002205636_AssessmentsV2QuestionParts AddMaintenanceFoundation --idempotent --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi -o sql/AddMaintenanceFoundation.sql
sqlcmd -S <server> -d <database> -i sql/AddMaintenanceFoundation.sql        (or open the file in SSMS)
```
Against a local copy only: `dotnet ef database update AddMaintenanceFoundation --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi --connection "<local copy connection string>"`.

### Smoke tests (not run) — local DB copy, «الصيانة» exists and is managed by the MaintenanceManager
1. **BranchManager** creates a ticket routed to «الصيانة» → the ticket is Open, a work order appears at stage 1 (WorkOrders/Index for the MaintenanceManager), and the MaintenanceManager gets the usual ticket notification. Tickets/Details shows the work-order banner and **no** «حل التذكرة». A forged `POST Tickets/Resolve` → toast, nothing changes.
2. **MaintenanceManager** (lands on WorkOrders/Index):
   - «بدء التقييم» → stage 2, ticket InProgress (status log row).
   - Complete the assessment with a category, an asset of the same branch and a priority change → stage 3, SLA recomputed. A forged `assetId` from another branch → refused.
   - Add two quotations (one supplier VAT-registered → 15% VAT, the internal technician → 0) and nominate one → stage 4. The approval log has a `Nominated` row; Ops gets a notification and the sidebar badge.
3. **MaintenanceManager blocked from approving:** `GET MaintenanceApprovals` and a forged `POST MaintenanceApprovals/Approve` → AccessDenied. No approve/reject buttons on Details.
4. **OperationsManager:**
   - Reject from the queue without a reason → refused; with a reason → quotation Rejected (greyed, reason shown), work order back to stage 3. A `Rejected` log row exists and the MaintenanceManager is notified.
   - The MaintenanceManager nominates the other quotation; Ops approves (from Details this time) → Approved, the other → NotSelected, executor = supplier, stage 5. An `Approved` log row appears in «سجل الاعتمادات».
5. **MaintenanceManager:** «بدء التنفيذ», then toggle «بانتظار قطع غيار» on/off. The SLA keeps counting; the list chip shows the flag.
6. **«بدون تكلفة» path:** a second work order at stage 3 → internal technician → straight to stage 5; the timeline shows stage 4 as skipped.
7. **QualityManager / CEO:** see «أوامر العمل» in the sidebar and both pages. No action buttons; forged POSTs → AccessDenied. CEO doesn't see «اعتماد الصيانة».
8. **SystemAdmin / BranchManager / Supervisor:** no maintenance links; `/WorkOrders` → AccessDenied.
9. **Old tickets unchanged:** a ticket with no department, or routed to a non-maintenance department, resolves/approves/reopens exactly as before, and no work order is created.
10. **Assets/Suppliers:** create an asset with an empty code → `AS-{code}-001` (or `AS-B{id}-001`); a duplicate code → error; deactivate → no longer offered at assessment. A supplier with a duplicate name → error.
11. **English UI + light theme + 390 px** on the four new pages.

## 2026-10-06 — Phase 2 built (after photos + invoices + branch confirmation + closing, stages 6–8) — NOT VERIFIED

**Request:** phase 2 on top of phase 1: stage 6 (after photos + invoice upload drawer, variance check), Ops invoice
approval + mark paid, the invoices page (design 5), stage 7 (BranchManager confirms/rejects), stage 8 (QM or Ops closes or
reopens through the existing Tickets/Approve and Reopen), and lists telling stage 7 from stage 8 apart.

**Status:** `dotnet build` 0 errors / 0 warnings; `has-pending-model-changes` clean. **Nothing applied to any database, the
app was not run.** Phase 1 was checked first: all of its files were in place, so nothing was missing.

### Data — migration `20261006173317_ExtendInvoicesForMaintenance` (additive only)
- **`Invoices` extended** (no new table):
  - New columns: `WorkOrderId`, `QuotationId`, `SupplierId`, `InvoiceNumber` (50), `PreTaxAmount`, `VatAmount`, `VariancePercent` (decimal 9,2), `VarianceReason`, `Status`, `RejectionReason`, `ApprovedById`/`ApprovedAt`, `PaidById`/`PaidAt`, `UpdatedAt`.
  - The existing `Amount` is the total and the existing `ImageUrl` is the file (image or PDF).
  - All new FKs are `Restrict`.
  - Filtered unique index `IX_Invoices_SupplierId_InvoiceNumber` (`WHERE SupplierId IS NOT NULL AND InvoiceNumber IS NOT NULL`).
- **`InvoiceStatus` enum** = `Approved=0, PendingApproval, Rejected, Paid`. Approved is deliberately the zero value. Every old row gets `Approved` from the column default, and the old «حل التذكرة» form keeps writing Approved rows **without a code change**. Maintenance invoices are always written as `PendingApproval` explicitly.
- **Hand-added data step:** `UPDATE Invoices SET Status='Approved' WHERE WorkOrderId IS NULL AND Status<>'Paid'` (EXEC-wrapped).
- **`WorkOrders`:** `ExecutionCompletedAt`, `SubmittedToBranchAt`, `BranchConfirmedAt`/`BranchConfirmedById`, `BranchRejectedAt`/`BranchRejectedById`/`BranchRejectionReason`, `ClosedAt`/`ClosedById`/`ClosedByRole`.
- **After photos — no new table:** they are the ticket's **`TicketAttachment` rows with `Purpose = Resolution`** (the existing attachment pattern + `IFileStorageService`). A work-order ticket never uses the old resolve form, so all its Resolution photos are after photos, and Tickets/Details already shows them to the branch as «صور توثيق الحل». The plan's `WorkOrderAttachment` table is therefore not built.
- **Idempotent SQL:** **`sql/ExtendInvoicesForMaintenance.sql`** (`dotnet ef migrations script AddMaintenanceFoundation ExtendInvoicesForMaintenance --idempotent`). Not applied. Apply `sql/AddMaintenanceFoundation.sql` first.

### Flow and rules (all enforced server-side)
- **Stage 5 → 6** `WorkOrders/CompleteExecution` (MaintenanceManager): execution must have started. Sets `ExecutionCompletedAt` (the SLA stops) and clears waiting-for-parts.
- **After photos:**
  - `WorkOrders/UploadAfterPhotos` and `RemoveAfterPhoto` take images only.
  - Allowed from the start of execution until the work order is sent to the branch.
- **Invoice upload** `MaintenanceInvoices/Create` (ManageWorkOrders):
  - The work order must be in scope, at stage 6, not «بدون تكلفة», and have an **approved quotation** (stored in `QuotationId`).
  - The supplier must be active; the invoice number is required and **unique per supplier** (friendly message + DB index + `DbUpdateException` caught).
  - Pre-tax amount > 0. VAT can be edited; if left empty it defaults to rate × pre-tax (0 for a non-VAT-registered supplier). 0 is allowed.
  - File (image or PDF) is mandatory.
  - **Variance** = (all non-rejected invoices on the work order incl. this one − approved quotation total) ÷ quotation total. **Above 10% → reason mandatory**, checked live in the drawer and again on the server. A snapshot is stored in `VariancePercent`.
  - The invoice is saved as `PendingApproval`, with a `Submitted` log row; Ops is notified.
- **Resubmit** `MaintenanceInvoices/Resubmit`:
  - Only for a `Rejected` invoice whose work order isn't closed. The same row goes back to `PendingApproval`.
  - The file is optional (the old one is kept if none is given); the same validation applies.
  - `Resubmitted` log row; Ops is notified.
- **Stage 6 → 7** `WorkOrders/SubmitToBranch`:
  - Requires ≥1 after photo, and either «بدون تكلفة» or ≥1 non-rejected invoice.
  - The branch must have an **active BranchManager**. If it doesn't, the step is refused, and every active **OperationsManager + QualityManager** gets an in-app notification (**the existing notification mechanism**), plus a «الفرع بدون مدير» chip on WorkOrders/Index and a warning on WorkOrders/Details.
  - On success: ticket → **Resolved** (status log row); the branch's BranchManager(s) are notified with a link to the **ticket**, since they have no ViewMaintenance.
- **Invoice approval** (`MaintenanceApprovalsController`, ApproveMaintenanceSpend = **Ops only**):
  - `Index` gains «فواتير بانتظار الاعتماد», showing the variance % and reason; a variance > 10% is highlighted.
  - `ApproveInvoice`; `RejectInvoice` (reason mandatory → back to the MaintenanceManager); **`MarkPaid`** (Approved → Paid). MarkPaid also works after closing and on old resolve-form invoices.
  - Every step writes `MaintenanceApprovalLog` (`EntityType = Invoice`). The history table shows quotation vs invoice.
- **Stage 7** — new `MaintenanceConfirmationsController` (policy **`ConfirmMaintenanceWork` = BranchManager only**):
  - Every request also checks: caller's `ManagedBranchId` == the ticket's branch, `IBranchAccessService`, and stage 7.
  - `Confirm` → stage 8, records who/when, notifies QM + Ops.
  - `Reject` (reason mandatory) → stage 5, ticket **Reopened**, `ExecutionCompletedAt` cleared, notifies the maintenance handler.
  - UI: a confirm/reject box on Tickets/Details; on Tickets/Index a «تأكيد الاستلام» row button plus a banner «أعمال صيانة بانتظار تأكيد استلامك: n».
- **Stage 8** — the existing `Tickets/Approve` / `Reopen` (ValidateTickets = QM + Ops), changed **only for tickets with a work order**:
  - Both require `Stage == Closure`.
  - Approve also requires every invoice to be Approved/Paid, or «بدون تكلفة» (`WorkOrderService.InvoicesAllowClosing`). It records `ClosedAt`/`ClosedById`/**`ClosedByRole`** and moves the work order to `Closed`.
  - Reopen → stage 5 (ticket Reopened; the existing reopen notification reaches the MaintenanceManager who sent it to the branch).
  - "Whoever acts first": the second attempt fails the existing `Status == Resolved` check.
  - Close/reopen buttons also appear on WorkOrders/Details for QM/Ops.
- **Lists (point 7, no new TicketStatus):**
  - Tickets/Index and Tickets/Branch show a wrench chip with the work-order stage under the status badge («بانتظار تأكيد الفرع» vs «بانتظار الإغلاق»).
  - Approve/reject buttons on Tickets/Index and Details show only at stage 8.
  - The QM dashboard «بانتظار قرارك» (`QualityDashboardService.LoadDecisionsAsync`) leaves out work-order tickets that aren't at stage 8.
  - The stage-6 chip text changed «بانتظار الفاتورة» → «بانتظار الإرسال للفرع» (a «بدون تكلفة» order has no invoice).

### Code
- **New:**
  - `Controllers/MaintenanceInvoicesController.cs` (Index, Create, Resubmit)
  - `Controllers/MaintenanceConfirmationsController.cs` (Confirm, Reject)
  - `Views/MaintenanceInvoices/Index.cshtml` (design 5 + drawer JS)
- **Changed:**
  - `WorkOrdersController`: CompleteExecution, UploadAfterPhotos, RemoveAfterPhoto, SubmitToBranch, details data, list flag
  - `MaintenanceApprovalsController`: ApproveInvoice, RejectInvoice, MarkPaid, pending invoices, entity in history
  - `TicketsController`: Approve/Reopen guards, stage on rows/details, `CanConfirmMaintenance`
  - `QualityDashboardService`
  - `WorkOrderService`: `syncTicketStatus` flag on `Move`, `SetTicketStatus`, branch-manager lookups, `NotifyRolesAsync`, `NotifyBranchManagersAsync`, `VariancePercent`, `InvoicesAllowClosing`
  - `MaintenanceSettingsService` (invoice labels/tones, variance text)
  - `SidebarDataService`: Ops badge = pending quotations + pending invoices
  - `_Layout`: «فواتير الصيانة» for Maintenance/Ops/QM/CEO
  - `Policies.cs` + `Program.cs` (`ConfirmMaintenanceWork`)
  - Views: `WorkOrders/Details` (before/after photos card, stage 5–6 next-step, stage 7/8/closed card, invoice card with mark-paid), `WorkOrders/Index`, `MaintenanceApprovals/Index`, `Tickets/Index`, `Tickets/Details`, `Tickets/Branch`
  - Models: `MaintenanceViewModels`, `TicketsViewModels`
  - `SharedResource.en.resx`: +133 keys, appended
- The old read-only `Invoices` page (ViewDashboard) is unchanged. It now also lists maintenance invoices, whatever their status.

### Not built / known gaps
- BranchHome «مطلوب منك النهارده» does not list stage-7 confirmations (it is built from the ticket Handler, which is the maintenance manager). The BranchManager gets a notification, a Tickets/Index banner and the Tickets/Details box instead.
- The "no branch manager" notification is sent on **every** refused «إرسال للفرع» attempt (no de-duplication).
- A newly uploaded invoice is saved, then its `Submitted` log row in a second save (needs the invoice id). If the second save failed, the invoice would exist without that log row.
- A file saved before a duplicate-number race on the DB index is left orphaned on disk.
- The SLA indicator restarts after a branch rejection/reopen (calendar hours, decided no-pause rule) — overdue time shows again.
- No payment reference / invoice date fields (not requested); the period filter uses the upload date.

### End-to-end smoke tests (not run) — local DB copy, both scripts applied, «الصيانة» managed by the MaintenanceManager, the branch has an active BranchManager
1. BranchManager creates a ticket routed to «الصيانة» → work order at stage 1.
2. MaintenanceManager: start assessment → finish it (category, asset) → add 2 quotations → nominate A.
3. Ops rejects A (reason) → stage 3 → MaintenanceManager nominates B → Ops approves B → stage 5.
4. MaintenanceManager: start execution → «إنهاء التنفيذ» → stage 6 (SLA chip gone).
5. «إرسال للفرع» with no after photo → refused. Upload 2 after photos.
6. «إرسال للفرع» with no invoice → refused.
7. Open the drawer from «رفع الفاتورة»; the work order is preselected and the supplier defaults to B's.
   - Enter a pre-tax amount; VAT fills at 15% (0 if the supplier is not VAT-registered); edit VAT by hand (and try 0).
   - Make the total >10% over B → the warning appears and the reason becomes required. A forged POST without a reason → refused.
   - Submit with a reason → PendingApproval; Ops gets a notification and the badge.
8. Ops queue shows the invoice with variance % + reason → **reject** (reason) → the MaintenanceManager is notified.
9. MaintenanceManager fixes it from Invoices «مرفوضة» → «تعديل وإعادة إرسال» → PendingApproval («معاد إرسالها» in the queue).
10. Ops **approves** the invoice. MaintenanceManager → «إرسال للفرع» → ticket Resolved, stage 7; the BranchManager is notified.
11. BranchManager: Tickets/Index banner + «تأكيد الاستلام» → ticket details show after photos → **reject** with a reason → ticket Reopened, work order stage 5.
12. MaintenanceManager: «إنهاء التنفيذ» → «إرسال للفرع» again (photos and the approved invoice are still there) → stage 7.
13. BranchManager **«تم الاستلام»** → stage 8; QM + Ops are notified; the QM dashboard «بانتظار قرارك» now lists it.
14. QM (or Ops) closes from WorkOrders/Details or Tickets → ticket Closed, work order Closed with «أغلقه: name (role)». The other role then trying → «لازم تكون بحالة تم الحل».
15. Ops: Maintenance invoices → «معتمدة غير مدفوعة» → «تسجيل كمدفوعة» (after closing) → Paid; the «مدفوعة هذا الشهر» box goes up; the log has a `Paid` row.
16. Old resolve-form invoice: shows as «معتمدة» with «من نموذج «حل التذكرة»», is not in the queue, and can be marked Paid.

**Negative tests:**
- MaintenanceManager forged POSTs to `MaintenanceApprovals/ApproveInvoice`, `RejectInvoice`, `MarkPaid`, `MaintenanceConfirmations/Confirm`, `Tickets/Approve`, `Tickets/Reopen` → AccessDenied.
- **Closing before branch confirmation:** forged `Tickets/Approve` at stage 7 → toast «لازم يكون مؤكد الاستلام…».
- **Closing with an unapproved invoice:** at stage 8 with an invoice Pending or Rejected → refused (button disabled; forged POST refused).
- **Duplicate invoice number** for the same supplier (also on resubmit and in a different case) → «رقم الفاتورة … مسجل بالفعل»; the same number for a different supplier → allowed.
- **Invoice without an approved quotation:** forged `Create` for a work order whose quotation isn't approved, or for a «بدون تكلفة» work order → refused.
- A BranchManager of **another** branch posting `Confirm`/`Reject` → Forbid. A Supervisor/CEO → AccessDenied.
- Branch with **no active BranchManager**: «إرسال للفرع» → refused + Ops/QM notification; the «الفرع بدون مدير» chip shows on the list.
- `Tickets/Reopen` on a work-order ticket at stage 7 → refused.
- **Non-maintenance tickets:** resolve → approve/reopen exactly as before; their new invoices are Approved, not in the queue, and markable as Paid.

## 2026-10-06 — Phase 3 built (branches & assets page + recurring failures) — NOT VERIFIED

**Request:** design C as «الفروع والأصول», one shared computation service for the numbers (to be reused by the phase-4
home and phase-5 reports), computed asset status, recurring failures, and a data-quality fix for the work order ↔ asset
link. Phases 1–2 were checked first and were complete.

**Status:** `dotnet build` 0 errors / 0 warnings; `has-pending-model-changes` clean. **No migration**: everything is
computed from existing columns. The app was not run.

### Metric definitions — `WebApi/Services/MaintenanceMetricsService.cs` (`IMaintenanceMetricsService`). Phases 4–5 MUST reuse these.
Every method takes the caller's scoped work orders (`IWorkOrderService.ScopedAsync`). Periods are business-local (`AppClock`).

| Metric | Definition |
|---|---|
| **Spend (period)** | Σ `Invoice.Amount` (total incl. VAT) of **maintenance** invoices (`WorkOrderId` set) with status **Approved or Paid**, by invoice date. **Invoice date = upload date (`Invoice.CreatedAt`)** — there is no separate invoice-date column. Old resolve-form invoices are not counted. |
| Month / year-to-date | from the 1st of the current business month / from 1 January |
| **Open work orders** | `Stage != Closed` (any stage 1–8) |
| **Average repair time (h)** | average of (`ExecutionCompletedAt` − `CreatedAt`) over **closed** work orders whose `ClosedAt` is in the period. The branch page uses year-to-date and shows how many closed orders it averages. Null (box shows «لا توجد أوامر مغلقة») when there are none. `ExecutionCompletedAt` is the last «إنهاء التنفيذ», so a branch rejection/reopen counts the time until the final completion. |
| **Asset failures (12 m)** | work orders on the asset created in the last 12 months (rolling, any stage) |
| **Asset repair cost (12 m)** | Approved/Paid invoices of the asset's work orders with invoice date in the last 12 months |
| **Recurring failure** | **≥ 3 work orders on the same asset created in the last 90 days** (rolling from now) — `RecurringAssetsAsync` exposes the list for the phase-4 «أعطال متكررة» card |
| **Work orders without an asset** | work orders past the assessment (`Stage` ≥ Quotation) with `AssetId` null |

### Asset status — computed, not stored (`AssetMaintenanceMetrics.Status`)
1. **خارج الخدمة** — when `Asset.Status = Retired` was set by hand (a manual fact; it wins).
2. **حرج** — a recurring failure (≥ 3 work orders in 90 days), **or** `ReplacementCost` is filled and the 12-month repair cost ≥ **60%** of it.
3. **يحتاج متابعة** — an open work order on the asset, **or** ≥ 2 work orders in the last 90 days.
4. **سليم** — otherwise.

The stored `Asset.Status` (Good/NeedsFollowUp/Critical) is still on Assets/Index and Edit as a manual field; this page
shows the computed one. «ملاحظة» shows real facts only:
- the 60% message (only when a replacement cost exists), with both amounts;
- «{n} أعطال في آخر 90 يوم» when the asset is recurring;
- «ضمان حتى / انتهى الضمان {date}» only when a warranty date is filled;
- otherwise «—».

«عطل متكرر — استبدال؟» is a visual hint only (no action).

### Page — `MaintenanceBranchesController` (`ViewMaintenance`: MaintenanceManager, Ops, QM, CEO)
- `Index(branchId, tab)`:
  - **Branch list:** every active branch, this month's spend + open work orders, sorted by spend (then open count). The first one is selected by default.
  - **Header:** branch manager (active BranchManager with that `ManagedBranchId`, else «غير معيّن») and the active asset count.
  - **Buttons:** «تذاكر الفرع» (Tickets/Branch — shown only when the caller has ViewTickets + access to that branch, so the MaintenanceManager, who has no branch access, doesn't get a 404 link); «تقرير الفرع» (this month / year-to-date CSV).
  - **4 stat boxes** (month spend, year spend, open work orders, average repair time).
  - A **data-quality bar** «n من m أمر عمل … غير مرتبطة بأصل», shown only when n > 0.
  - **Tabs:** «الأصول والمعدات» (asset → `Asset` details), «سجل الصيانة» (all stages → WorkOrders/Details), «الفواتير» (→ MaintenanceInvoices filtered by branch). «الصيانة الدورية» is **not built** (no data).
  - «إضافة أصل» (ManageWorkOrders only) → `Assets/Create?branchId=`.
- `Asset(id)`: computed status, recurring flag, 12-month failures/cost, replacement cost, facts, notes, work-order history and invoices; «تعديل» → Assets/Edit (ManageWorkOrders only).
- `Export(branchId, period=month|year)`: one CSV with the branch's work orders (created in the period) and maintenance invoices (dated in the period), **UTF-8 with BOM** (same as Visits/Export), file name «تقرير صيانة - {branch} - {yyyy-MM | yyyy}.csv». No Excel library.
- Read-only for QM/CEO: there is no POST on this controller; add/edit stays on `AssetsController` (ManageWorkOrders).
- Sidebar: «الفروع والأصول» under «الصيانة» for MaintenanceManager, QM/Ops and CEO.

### Data quality — the asset link at assessment (implemented as a small, reviewable change)
- `WorkOrders/CompleteAssessment` now **requires an explicit choice**: an active asset of the ticket's branch, or **«غير مرتبط بأصل»** (form value `none`, `WorkOrdersController.NoAssetChoice`). An empty choice → toast.
- **No DB change.** "Not linked" is still stored as `AssetId = null`, so the gap counter counts both old (phase-1) assessments and deliberate «غير مرتبط بأصل» picks.
- Change surface: the `assetId` parameter became `string?` + one validation block; the form's select is `required` with the two fixed options. Revert = restore `int? assetId` and the old «-- بدون أصل --» option.
- **Trade-offs:**
  - **(+)** asset numbers (failures, cost, recurring, حرج) become trustworthy.
  - **(+)** the manager must consciously say "no asset" instead of skipping by default.
  - **(−)** one more required field per assessment.
  - **(−)** assets must be registered first (a «+ أصل جديد لهذا الفرع» link is next to the select).
  - **(−)** "deliberately unlinked" and "old, never asked" look the same in the data. If that distinction ever matters, a `WorkOrder.AssetNotApplicable` bit (one small migration) would separate them.

### Code
- **New:**
  - `Services/MaintenanceMetricsService.cs` (registered in `Program.cs`)
  - `Controllers/MaintenanceBranchesController.cs`
  - `Views/MaintenanceBranches/{Index, Asset, _AssetFacts, _WorkOrderTable, _InvoiceTable}.cshtml`
- **Changed:**
  - `Models/MaintenanceViewModels.cs`
  - `WorkOrdersController.CompleteAssessment` + `Views/WorkOrders/Details.cshtml` (asset select)
  - `_Layout.cshtml` (sidebar)
  - `SharedResource.en.resx` (+47 keys, appended)

### Not built / gaps
- No invoice-date field: spend periods use the upload date.
- Asset metrics include active assets only (an inactive asset's details page shows its facts without the counters).
- Tickets/Branch isn't reachable for the MaintenanceManager (no branch access), so the button is hidden for it.
- The CSV covers work orders *created* in the period, not those *active* in it.

### Smoke tests (not run) — local DB copy with phases 1–2 applied
1. **Branch with no assets:** the assets tab shows «لا توجد أصول مسجلة لهذا الفرع.»; the header says 0 assets; «إضافة أصل» preselects that branch.
2. **Branch with no invoices:** month/year spend show 0 in the currency from settings; the invoices tab shows «لا توجد فواتير صيانة.»; the branch sits low in the list (sorted by spend).
3. **Recurring asset:** three work orders on one asset within 90 days (assess each with that asset) → the row shows **حرج** + «عطل متكرر — استبدال؟» and the note «3 أعطال في آخر 90 يوم». With 2 → **يحتاج متابعة**; an open work order alone → يحتاج متابعة.
4. **60% rule:** set a replacement cost below 1/0.6 × the approved/paid invoices of the last 12 months → حرج + the 60% note. With no replacement cost → no 60% note.
5. **Average repair time:** close a work order → the box shows hours «على 1 أمر مغلق هذه السنة»; with none closed → «لا توجد أوامر مغلقة هذه السنة».
6. **Asset link:** completing an assessment without a choice → refused; «غير مرتبط بأصل» → accepted and the branch's gap bar counts it.
7. **CSV:** «تقرير الفرع» → «هذا الشهر (CSV)» opens in Excel with correct Arabic (BOM), both sections and the currency in the invoices header; the «من بداية السنة» version includes earlier months.
8. **Roles:**
   - CEO/QM: see the page, the asset details and the CSV, but no «إضافة أصل»/«تعديل»; a forged `Assets/Create` POST → AccessDenied.
   - MaintenanceManager: sees everything plus add/edit, and no «تذاكر الفرع» button.
   - SystemAdmin/BranchManager: `/MaintenanceBranches` → AccessDenied.

## 2026-10-06 — Phase 4 built (maintenance home + settings + monthly budget) — NOT VERIFIED

**Request:**
- The MaintenanceManager's home (design A, with the «صباح الخير» greeting), plus a maintenance settings page and a monthly budget.
- Every number reuses the phase-3 shared service.
- Time zone, week start and greeting time are not changed.

Phases 1–3 were checked first and were complete.

**Status:** `dotnet build` 0 errors / 0 warnings; `has-pending-model-changes` clean. The migration is generated and **not
applied**. The app was not run.

**"Home-header standard":** no MemoryClaude document has that name. I followed the existing homes:
- the QualityManager dashboard's top line + period switch + KPI cards (dashboards.md 2026-09-29);
- the BranchHome greeting card (`.bh-greet` + `.bm-ring.bh-ring`, «صباح الخير / مساء الخير يا {first name}», `AppClock.Now.Hour < 12` — the app's existing rule, untouched).

### Data — migration `20261006181933_AddMaintenanceBudgetsAndSettingsLog` (needed: the budget, the target and the change log had no home)
- `MaintenanceSettings.RepairTimeTargetHours` (`int NULL`).
- `MaintenanceBudgets` (Year, Month, Amount decimal(18,2), BaseEntity audit fields; unique `(Year, Month)`) — company-wide only.
- `MaintenanceSettingsChangeLogs` (Field, OldValue, NewValue, ChangedById → AspNetUsers Restrict, ChangedAt) — append-only.
- Idempotent SQL: **`sql/AddMaintenanceBudgetsAndSettingsLog.sql`**. Apply after the phase 1 and 2 scripts.

### Period switch (`?period=month|week|today`, default month) — what changes and what doesn't
- Period starts come from the app's existing calendar: today = `AppClock.Today`, week = `AppClock.WeekStart` (whatever the app's week start is), month = the 1st. Each period runs to "now". Helper: `MaintenanceMetricsService.PeriodStartUtc`.
- **Changes with the period:**
  - the spend card; its «% من الميزانية» shows **only for the month** and only when a budget is set;
  - the average repair time;
  - the «المصروف حسب الفرع» section: per-branch bars + the paid / approved-unpaid bar; «المتبقي من الميزانية» shows only for the month with a budget set.
- **Always "now":**
  - open work orders (+ the change vs exactly 7 days ago);
  - overdue SLA (+ urgent);
  - awaiting the Operations Manager;
  - the action line, the worklist, pending invoices and recurring failures.
- **Always this calendar month:** SLA compliance (the top line and the ring).

### How each number is computed (all `IMaintenanceMetricsService`)
- **SLA compliance %** — `SlaComplianceAsync`: of the work orders whose SLA clock stopped (`ExecutionCompletedAt`) this month, the share that stopped on or before `SlaDueAt`. No such work orders → no % (ring «لا توجد بيانات», top-line part hidden).
- **Open work orders** — `OpenNowAsync` (Stage ≠ Closed; the same rule as the branches page).
  - Change vs last week: `OpenAtAsync(now − 7 days)` = created before that moment and not closed by then (`ClosedAt` null or later).
  - Hidden when no work order existed 7 days ago.
- **Overdue** — `OverdueNowAsync`: SLA still running (stage ≤ Execution) and `SlaDueAt` passed; «منها n عاجلة» = Priority Urgent.
- **Awaiting the Operations Manager** — `AwaitingOperationsAsync`: nominated quotations at stage 4 + `PendingApproval` maintenance invoices. Labelled «بانتظار اعتماد مدير التشغيل» for everyone; only the OperationsManager gets a link (to its queue).
- **Spend** — `SpendAsync` (the phase-3 definition: Approved + Paid maintenance invoices by upload date).
  - % of budget = spend ÷ `MonthBudgetAsync(current month)`.
  - Breakdown = `SpendBreakdownAsync` (Paid vs Approved, same invoices; they sum to the spend).
  - Per branch = `SpendByBranchAsync`. The branches page's month spend now uses this same method.
- **Average repair time** — `AverageRepairHoursAsync` (closed in the period, creation → `ExecutionCompletedAt`) vs `RepairTimeTargetHours` (hidden when unset).
- **Worklist** — the 8 top open work orders, in the same order as WorkOrders/Index (Urgent→Low, then `SlaDueAt`).
  - Cost = non-rejected invoices total, or else the nominated/approved quotation total.
  - «كل أوامر العمل (n)» → WorkOrders/Index.
- **Recurring failures** — `RecurringAssetsAsync` (phase 3 rule); «استبدال؟» is text only.

### Action line (greeting card) — role-specific, only non-zero items, never «اعتمادك» for the MaintenanceManager
- **MaintenanceManager:**
  - «n أوامر متأخرة عن الـSLA»
  - «n رجعت للتنفيذ (رفض الفرع أو إعادة فتح)» (stage 5 + ticket Reopened)
  - «n عرض سعر مرفوض محتاج بديل» (stage 3 with a rejected quotation)
  - «n فواتير مرفوضة محتاجة تعديل»
  - «n محتاجة تقييم» (stages 1–2)
  - «n محتاجة عروض أسعار» (stage 3, no rejection)
  - «n محتاجة صور «بعد»/فاتورة وإرسال للفرع» (stage 6)
  - Each item links to the matching filtered list.
- **OperationsManager:** «n طلبات بانتظار اعتمادك» (it is the approver) + «n أوامر بانتظار الإغلاق».
- **QualityManager:** «n أوامر بانتظار الإغلاق».
- **CEO:** none.
- Nothing to show → «مفيش حاجة مستنياك دلوقتي».

### Pages
- **`MaintenanceHomeController.Index`** (`ViewMaintenance`).
  - **The MaintenanceManager now lands here** (`RoleLandingPage`; it was `WorkOrders/Index` since phase 1, `Tickets/Index` before that). No other role's landing changed.
  - Pending invoices card: «اعتماد» (POST `MaintenanceApprovals/ApproveInvoice` + returnUrl) only for the OperationsManager — the server policy is unchanged, so a forged POST from anyone else → AccessDenied. Reject needs a reason, so it links to the queue. Everyone else sees the list read-only with «بانتظار مدير التشغيل».
  - Hidden (phase 5 doesn't exist): «التقرير الأسبوعي» and «التقرير». Also hidden when there's no data: budget %, remaining, week change, target line, the spend card's section (when spend = 0 and no budget), the pending-invoices card and the recurring card.
- **`MaintenanceSettingsController`**:
  - `Index` (`ViewMaintenance` — QM/CEO/MaintenanceManager see it read-only, inputs disabled).
  - `Update` + `SetBudget` (`ApproveMaintenanceSpend` = Ops only, checked on the server).
  - SLA hours 1–2000, VAT 0–100, target optional 1–2000; currency display-only.
  - The page says SLA changes apply to **new** work orders only. Nothing touches existing `WorkOrders` rows: due times are snapshots from `AttachIfMaintenanceAsync`, recomputed only on that work order's own priority change at assessment.
  - Every changed field → one change-log row (old → new); the last 30 are shown.
  - Budgets: rows for the current month + 11 future months, plus past months (up to 6 back) that had a budget, read-only once over; an empty amount removes a budget; each change logged as «Budget yyyy-MM».
- **Sidebar:** «لوحة الصيانة» at the top of «الصيانة», and «إعدادات الصيانة» after «الفروع والأصول», for MaintenanceManager, QM/Ops and CEO.

### Changed from design A
- **5 cards instead of 4:** the request lists overdue as its own card. The design's «صباح الخير» card text is the role-specific action line.
- **No hero SLA target text, no «+4 عن الأسبوع الماضي»-style text without data.** The budget % shows only with a budget; the «الهدف» line only with a target.
- **No «القاعدة» banner, no weekly report link** (phase 5).
- **The design's 4 KPI tiles become a 2×3 / 3-column grid** next to the greeting card.

### Recommendations (not built)
- **Per-branch budgets:** not yet.
  - Branch spend is lumpy (one compressor = a month's budget), so a per-branch % would mostly be noise until there are 6–12 months of history.
  - Revisit after a few months of data. When needed: a nullable `BranchId` on `MaintenanceBudgets` (unique `(Year, Month, BranchId)`), plus a per-branch % on the branches page.
- **Operations Manager home:** recommended later, as a small page rather than a copy of this one:
  - approvals queue counts + oldest waiting item;
  - this month's spend vs budget;
  - approved-unpaid invoices to pay;
  - work orders awaiting closure.

  Today the OperationsManager can use this home (its action line already shows its approvals and closures) plus the queue.

### Code
- **New:**
  - `Domain/Entities/MaintenanceBudget.cs`, `MaintenanceSettingsChangeLog.cs`
  - `Controllers/MaintenanceHomeController.cs`, `Controllers/MaintenanceSettingsController.cs`
  - `Views/MaintenanceHome/Index.cshtml`, `Views/MaintenanceSettings/Index.cshtml`
  - the migration
- **Changed:**
  - `MaintenanceSettings.cs` (+`RepairTimeTargetHours`)
  - `IApplicationDbContext`/`ApplicationDbContext` (2 DbSets)
  - `MaintenanceConfigurations.cs`
  - `MaintenanceMetricsService.cs`: +`SlaComplianceAsync`, `OpenNowAsync`, `OpenAtAsync`, `OverdueNowAsync`, `AwaitingOperationsAsync`, `SpendBreakdownAsync`, `SpendByBranchAsync`, `MonthBudgetAsync`, `MaintenancePeriod`, `PeriodStartUtc`; `BranchSummariesAsync` now reuses `SpendByBranchAsync`
  - `Models/MaintenanceViewModels.cs`
  - `Services/RoleLandingPage.cs`
  - `_Layout.cshtml`
  - `SharedResource.en.resx` (+77 keys)

### Smoke tests (not run) — local DB copy, all three maintenance scripts applied
1. MaintenanceManager signs in → lands on «لوحة الصيانة». Other roles land where they did before.
2. **Action line:**
   - only non-zero items, each link opening the right filtered list;
   - never «اعتمادك» for the MaintenanceManager;
   - with nothing pending → «مفيش حاجة مستنياك دلوقتي».
   - The OperationsManager sees «n طلبات بانتظار اعتمادك».
3. **No budget** for this month → the spend card has no %, and the spend section has no «المتبقي». **Set one** (Ops, settings) → both appear on the month view, and disappear on week/today.
4. **SLA change:** note an open work order's due time (WorkOrders/Details tooltip) → Ops changes the SLA hours → that work order's due time is unchanged; a NEW ticket routed to «الصيانة» gets the new hours; the change log shows old → new + who.
5. **MaintenanceManager:**
   - settings page read-only (inputs disabled, no save/budget buttons);
   - a forged `MaintenanceSettings/Update` or `SetBudget` POST → AccessDenied;
   - no «اعتماد» on the home's invoice card (a forged `ApproveInvoice` → AccessDenied).
6. **OperationsManager:** can edit settings and budgets; «اعتماد» on the home works and returns to the home. Past-month budget POST → «الشهر ده خلص».
7. **Same numbers as «الفروع والأصول»:** for the month, the sum of the home's per-branch bars = Σ of the branches page's month spend, and each branch bar = that branch's «مصروف الشهر». Open work orders on the home = Σ of the branch list's open counts (for full-access roles).
8. Average repair time with no closed work orders in the period → «لا توجد أوامر مغلقة في الفترة»; with a target set → «الهدف n س» (green when at or under the target).
9. Period switch: week/today change only the spend card, the average and the spend section; the other cards stay the same.
10. QM/CEO: can view the home and the settings (read-only); CEO has no action line. SystemAdmin/BranchManager → AccessDenied.

## 2026-10-06 — Phase 5 built (report + exports + «تقرير جاهز» notification) — NOT VERIFIED

**Request:**
- The maintenance & spending report (design 6), with filters in the URL.
- CSV export and a print-to-PDF view; the PDF comes from the browser's «طباعة ← حفظ كـPDF», decided by the user (no server-side library, which might need installs on site4now and often mishandles Arabic/RTL).
- A once-per-period «تقرير جاهز» notification.
- Wire the phase-4 report links; add «التقارير» to the sidebar.
- Time zone and week start untouched.

Phases 1–4 were checked first and were complete.

**Status:** `dotnet build` 0 errors / 0 warnings; `has-pending-model-changes` clean. The migration is generated and **not
applied**. The app was not run.

### Data — migration `20261006183926_AddSlaComplianceTarget`
- Only `MaintenanceSettings.SlaComplianceTargetPercent` (`int NULL`), edited on the settings page (Ops), with change log, 1–100 or empty.
- SQL: **`sql/AddSlaComplianceTarget.sql`** (idempotent).
- The notification needs **no table**: a new `NotificationEntityType.MaintenanceReport = 5` (appended; 17 chars, fits the 20-char column), with `RelatedEntityId` = period code.

### Filters (all in the query string — a link reproduces the report)
- `period`:
  - `week`: the week containing `from` (default today), using **the app's week start** (`AppClock.FirstDayOfWeek`, via `MaintenanceReportPeriod.WeekStartOf`, same formula as `AppClock.WeekStart`).
  - `month`: the month containing `from`.
  - `custom`: `from`–`to` inclusive, max 366 days, swapped if reversed.
- The current week/month runs to today.
- `branchId` (empty = all active branches).
- ‹ › arrows step weeks/months; a future period isn't offered.
- **Previous period** = the same number of days right before `from`.

### Metric rules (all via `IMaintenanceMetricsService` — same numbers as the home and «الفروع والأصول»)
| KPI / section | Rule |
|---|---|
| إجمالي المصروف | `SpendAsync` (Approved/Paid maintenance invoices by upload date) |
| أوامر مغلقة | `ClosedCountAsync`: `Stage = Closed` with `ClosedAt` in the period |
| الالتزام بالـSLA % | `SlaComplianceAsync` (now with an optional branch): of the work orders whose execution finished in the period, the % finished on/before `SlaDueAt`. Target line = `SlaComplianceTargetPercent`, hidden when unset |
| متوسط تكلفة الأمر | spend ÷ `SpentWorkOrderCountAsync` (distinct work orders with ≥1 counted invoice in the period) |
| أعطال متكررة | `AssetMetricsAsync(...).IsRecurring` — the phase-3 rule (≥3 work orders in the last 90 days, rolling **from today**, not the report period). Branch filter applies. **No previous-period change** (there is no history of that flag). |
| Change lines | vs the previous period. Shown only when the previous value is > 0 (spend, closed, average cost) or the previous SLA had ≥1 finished work order. Spend/cost: % change, up = red. Closed: count difference, up = green. SLA: point difference, up = green. |
| المصروف آخر 6 شهور | `MonthlySpendAsync`: the 6 business months ending with the report's last month; **months with 0 are left out**. Chart.js 4.4.4 from jsdelivr, colors from the theme tokens (copied from `Dashboard/Branch` — **BranchHome has had no chart since 2026-10-02**). The current month is accent-colored. Hidden when no month has spend. |
| حسب الفرع | `SpendByBranchAsync`, bars relative to the top branch. Factual line: «{branch} = {share}% من المصروف — أعلى أمر: #ticket {asset name or title} ({amount})» from `TopWorkOrdersAsync(top branch, 1)`. No causes. |
| حسب التصنيف | `SpendByCategoryAsync` (the work order's category; none → «غير مصنف»): stacked bar + list with amount and %. |
| أعلى 3 أوامر تكلفة | `TopWorkOrdersAsync(…, 3)` = Σ counted invoices dated in the period, per work order → WorkOrders/Details. |
| أداء الموردين | `SupplierPerformanceAsync`, per executor supplier: **work orders = execution finished (`ExecutionCompletedAt`) in the period; in SLA % = of those, finished on/before `SlaDueAt`; spend = counted invoices in the period whose `Invoice.SupplierId` is that supplier.** A supplier shows if it has either. |

### Recommendation rules («توصيات» — fixed, real data only; the card is hidden when none fires)
1. **Replace an asset** (not retired, branch filter applies, from `AssetMetricsAsync` — "now"):
   - if its 12-month repair cost ≥ 60% of its replacement cost (only when a replacement cost is set) → «استبدال X (فرع): تكلفة إصلاحه في 12 شهر … = n% من سعر الاستبدال …»;
   - else if it's a recurring failure → «استبدال X (فرع)؟ n أعطال في آخر 90 يوم.»
2. **Review a supplier:** ≥ **3** work orders finished in the period AND SLA % < **70%** → «مراجعة المورد X: n% بس من أوامره خلصت في الـSLA (a من b).»
   - 70% / 3 = `MaintenanceReportService.SupplierSlaReviewPercent` / `SupplierSlaMinWorkOrders`.
   - The minimum sample stops one late job from flagging a supplier.
3. **Category growth:** previous-period spend > 0 AND current ≥ **1.5×** previous → «مصروف «X» زاد n% عن الفترة السابقة (قبل ← بعد).»
   - 1.5 = `CategoryGrowthFactor`.
   - A category with no previous spend never fires (can't grow from nothing).

### Exports
- **Excel = CSV:** `Export` with the same query string. One file in this order:
  1. the header (title, period, branch, currency);
  2. the KPIs + previous period;
  3. monthly spend;
  4. by branch (amount + %);
  5. by category (amount + %);
  6. the top work orders;
  7. suppliers;
  8. recommendations.

  UTF-8 with BOM. File name «تقرير الصيانة - {branch|كل الفروع} - {from}_{to}.csv».
- **«تحميل PDF»** = `window.print()`. The page adds `body.report-print`, so the existing site.css print block applies: A4, header/sidebar/toasts/`.no-print` hidden, layout flows, colors kept. The view adds:
  - a print-only title (period · branch · currency · printed time);
  - `.mr-section` blocks that never split;
  - a page break before the suppliers/top/recommendations row.

  On `beforeprint` the page switches to the light theme and redraws the chart with light colors (no animation); `afterprint` restores both. RTL comes from the page (`dir="rtl"`). **No server-side PDF library** — not needed: the browser renders Arabic/RTL correctly, and the host can't install headless browsers.

### «تقرير الأسبوع / الشهر جاهز» notification (existing bell)
- `MaintenanceReportNotifier.EnsureAsync(userId)` is called from `SidebarDataService.GetAsync`, i.e. on every signed-in page, before the bell renders. It runs only for users passing `ViewMaintenance` (MaintenanceManager, Ops, QM, CEO) and is wrapped in try/catch, so it can never break a page.
- It ensures the user has one notification for the **previous** week (`WeekStartOf(today) − 7`) and one for the **previous** month.
  - Key = `NotificationEntityType.MaintenanceReport` + `RelatedEntityId = kind × 100000000 + yyyyMMdd` of the period start (1 = week, 2 = month). That makes it once per user per period, with no new table.
  - Skipped while no work order existed before that period's end (a fresh install doesn't notify about empty periods).
- Message (stored → Arabic): «تقرير الصيانة للأسبوع (start – end) جاهز» / «تقرير الصيانة لشهر {اسم الشهر} جاهز».
- Link via `EntityLinks` → `MaintenanceReports?period=week|month&from=start` (the full previous period). Bell icon `chart-column`.
- Cost: one small indexed query per page view for those roles (plus at most two inserts per period).

### Links / sidebar
- Home: «التقرير الأسبوعي» (top line) → `?period=week`; «التقرير» on the spend-by-branch card → the same period (month / week / today as a one-day custom range).
- Sidebar: «التقارير» after «الفروع والأصول» for MaintenanceManager, QM/Ops and CEO.

### Changed from design 6
- **5 KPI cards with real change lines only.** No invented «▲8 عن أغسطس».
- **The chart is in absolute currency**, not «ألف ج.م».
- **The top-branch line names the most expensive work order/asset, not a cause.**
- **The branch filter is a dropdown.**
- **The design's «يتبعت تلقائي للإدارة» text isn't shown** (no email). The notification replaces it.

### Code
- **New:**
  - `Services/MaintenanceReportService.cs` (`MaintenanceReportPeriod`, `IMaintenanceReportService` + CSV, `IMaintenanceReportNotifier`)
  - `Controllers/MaintenanceReportsController.cs`
  - `Views/MaintenanceReports/Index.cshtml`
  - the migration
- **Changed:**
  - `MaintenanceMetricsService.cs`: +`ClosedCountAsync`, `SpentWorkOrderCountAsync`, `MonthlySpendAsync`, `SpendByCategoryAsync`, `TopWorkOrdersAsync`, `SupplierPerformanceAsync`; `SlaComplianceAsync` got an optional branch
  - `MaintenanceSettings.cs`, the settings controller + view (SLA target)
  - `NotificationEntityType.cs`, `EntityLinks.cs`, `NotificationBellViewComponent.cs`
  - `SidebarDataService.cs` (notifier call)
  - `Program.cs` (DI)
  - `Views/MaintenanceHome/Index.cshtml` (2 links)
  - `_Layout.cshtml`
  - `Models/MaintenanceViewModels.cs`
  - `SharedResource.en.resx` (+50 keys)

### Smoke tests (not run) — local DB copy, all four maintenance scripts applied
1. **Same numbers:** for the current month and all branches, the report's spend = the home's month spend = Σ «الفروع والأصول» month spend. With one branch, the report's spend = that branch's «مصروف الشهر». Each by-branch bar = the home's bar for that branch.
2. **Custom range:** «مخصص» 2026-09-01 → 2026-09-30 = the same numbers as «شهري» for September (← arrow); a reversed range is swapped.
3. **Shared link:** copy the URL (with `branchId`), open it in another browser/user → the same report.
4. **CSV:** Excel opens it with correct Arabic (BOM), all sections, respecting the filters.
5. **Print:** «تحميل PDF» → Save as PDF → light background, no sidebar/header/buttons, RTL text, the chart visible, sections not split, suppliers on a new page. After closing the dialog, the page is back in its theme.
6. **Recommendations:** with no asset over 60% / recurring, no supplier < 70% with ≥ 3 jobs and no category ≥ 1.5× → the card isn't shown at all.
7. **Notification:** first page view in a new week → one «تقرير الصيانة للأسبوع … جاهز» (and in a new month, one «لشهر …»). Reloading or signing in again creates **no duplicate**. The link opens the previous period. BranchManager/Supervisor never get it.
8. **SLA target:** empty → no «الهدف» line; set to 90 (Ops) → the line appears, green at or above it.
9. **Change lines** are hidden when the previous period has no data (e.g. the first week after go-live).
10. **Roles:** CEO/QM/MaintenanceManager/Ops can open the report and the CSV; SystemAdmin/BranchManager → AccessDenied.

## GO-LIVE CHECKLIST — whole maintenance module (phases 1–5), in this order

Do steps 1–9 on a **copy** of the production DB with the app pointed at the copy (a local connection-string override — `appsettings.json` points at production). Then repeat steps 2–8 on production during a quiet window.

1. **Back up production.** Restore the backup as a test copy. Point a local run of the app at the copy only.
2. **Check the migration history.** `SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId` must already end with `20261002205636_AssessmentsV2QuestionParts` (`Program.cs` does not migrate on startup — stale item 28). If anything earlier is missing, apply its `sql/*.sql` first.
3. **Apply the 5 maintenance scripts, in this exact order** (each is idempotent; SSMS or `sqlcmd -S <server> -d <db> -i <file>`):
   1. `sql/AddMaintenanceFoundation.sql`
   2. `sql/ExtendInvoicesForMaintenance.sql`
   3. `sql/AddMaintenanceBudgetsAndSettingsLog.sql`
   4. `sql/AddSlaComplianceTarget.sql`
   5. `sql/AddDepartmentSystemFlags.sql` *(2026-10-07)* — read its PRINT output: it says whether «الصيانة»/«التشغيل»/«الجودة» got their flag by name or must be marked by hand.
   6. `sql/AddTicketTypeMaintenanceFlag.sql` *(2026-10-08)* — then mark the maintenance ticket type on «أنواع التذاكر» («تحديد كنوع صيانة»); without it audit tickets are never routed to maintenance (tickets.md → "2026-10-08").

   Then check that `__EFMigrationsHistory` has the 6 new rows, `SELECT * FROM MaintenanceSettings` has the seeded row (SLA 24/48/72/168, VAT 15, ر.س), `MaintenanceCategories` has 6 rows, `Suppliers` has «الفني الداخلي», and old invoices are `Status = 'Approved'`.
4. **The maintenance department:**
   - `SELECT Id, Name, IsMaintenance FROM Departments WHERE Name IN (N'الصيانة', N'فريق الصيانة')`. «الصيانة» must show `IsMaintenance = 1`.
   - If «الصيانة» isn't flagged (PRINT said NOT SET): Departments → Edit «الصيانة» (or create it) → «دور القسم في النظام» = «قسم صيانة» *(2026-10-07: the screen sets the flag — no SQL UPDATE)*.
5. **Retire «فريق الصيانة»** — the manual steps in section 5.4:
   1. take stock;
   2. mark «الصيانة» as «قسم صيانة»;
   3. unassign the old team's manager, then assign the manager to «الصيانة»;
   4. re-route its open tickets to «الصيانة»;
   5. members;
   6. «إنشاء أوامر العمل الناقصة» (QM/Ops) for the re-routed open tickets;
   7. deactivate, never delete. *(Updated 2026-10-07.)*
6. **The Maintenance Manager:**
   - The account has the role `MaintenanceManager`, is active, and is the **manager of «الصيانة»** (Departments → Edit «الصيانة» → «مدير القسم»).
   - Signing in lands on «لوحة الصيانة»; the sidebar shows the «الصيانة» section.
7. **People the flow depends on:**
   - At least one **active OperationsManager** account (the only approver — without it, quotations and invoices can never be approved).
   - **Every branch has an active BranchManager** (stage 7 is blocked otherwise; the work order shows «الفرع بدون مدير»).
   - Set `Branch.Code` on branches now if you want readable asset codes (`AS-{code}-NNN`; otherwise `AS-B{id}-NNN`).
8. **Fill the settings and master data:**
   - The OperationsManager, on «إعدادات الصيانة»: SLA hours (defaults 24/48/72/168), VAT %, repair-time target (optional), SLA compliance target % (optional), and the budget for the current month (+ upcoming months).
   - The MaintenanceManager:
     - registers **suppliers** (the VAT-registered flag matters; «الفني الداخلي» already exists);
     - registers **assets per branch** («الفروع والأصول» → «إضافة أصل»; set the replacement cost where known — it drives the 60% rule).
9. **One full end-to-end test on the copy**, as one walk-through:
   1. The BranchManager creates a ticket → «الصيانة».
   2. The MaintenanceManager: assessment (with an asset) → 2 quotations → nominate.
   3. Ops rejects → the MaintenanceManager re-nominates → Ops approves.
   4. The MaintenanceManager: execution → «إنهاء التنفيذ» → after photos + an invoice > 10% over (reason).
   5. Ops rejects the invoice → the MaintenanceManager resubmits → Ops approves.
   6. «إرسال للفرع» → the BranchManager rejects → the MaintenanceManager re-finishes and re-sends → the BranchManager confirms.
   7. QM (or Ops) closes → Ops marks the invoice paid.
   8. Check the home, «الفروع والأصول», the invoices page and the report all agree.
   9. Export the CSV, print the PDF.
   10. A non-maintenance ticket still resolves/approves exactly as before.
   11. Run the negative tests in the phase 2 and 4 sections (the MaintenanceManager can't approve/confirm/close/edit settings; closing before confirmation; unapproved invoice; duplicate invoice number; no approved quotation).
10. **Production:**
    - Deploy the app build.
    - Repeat steps 2–8 on production. Step 9 isn't needed — at most a smoke ticket, closed and cleaned up.
    - Tell users: the MaintenanceManager's home changed; maintenance tickets now go through work orders; tickets routed to maintenance *before* go-live keep the old «حل التذكرة» flow.

## 2026-10-06 — FIXED LAYOUT rule + maintenance home rebuilt to design A + dev-only demo seeder — NOT VERIFIED

**New rule (user, replaces "hide any element without data" for every maintenance page):** the layout is fixed and
always matches the design.
- Every section, card and stat box is always rendered in its place, at the same size whether empty or full.
- With no data it shows **0, «—», or a short message** — and still **never an invented number**.
- This supersedes every "hidden when …" note in the phase 2–5 sections above for these pages (current-state stale item 32).
- What is still hidden: elements that depend on **permissions**, not data. Examples: «اعتماد» for non-Ops; «إضافة أصل» for non-MaintenanceManager; «تذاكر الفرع» when the caller can't open that branch's tickets; the upload drawer.

### Maintenance home (`Views/MaintenanceHome/Index.cshtml`, rewritten)
- **Top line:** date + «الالتزام بالـSLA هذا الشهر» (always; «—» without data) · period switch + «التقرير الأسبوعي» (always).
- **Hero row:** `grid-cols-1 md:grid-cols-2 xl:grid-cols-[1.5fr_repeat(4,minmax(0,1fr))]` — on desktop the greeting card + exactly **4 cards** in one row; on tablet the greeting full width, then 2×2; on phones everything stacked.
  - **The separate «متأخرة عن الـSLA» card is removed** (the phase-4 prompt's 5th card was a mistake). Overdue stays in the action line and the worklist SLA column.
- **Greeting card:** text + the ring (always; «—» inside without SLA data). The action line shows the real non-zero items, or «مفيش حاجة مستنياك دلوقتي». It keeps the dark-green `.bh-greet` gradient in both themes.
- **Cards and their always-present sub-lines:**
  1. **أوامر عمل مفتوحة** — «±n عن الأسبوع الماضي», «زي الأسبوع الماضي», or «عن الأسبوع الماضي: —».
  2. **بانتظار اعتماد مدير التشغيل** — «q عروض أسعار · i فواتير».
  3. **مصروف الشهر/الأسبوع/اليوم** — «n% من الميزانية», or «لم تُحدد الميزانية» (a link to settings for Ops), or «من الميزانية الشهرية: —» on week/today.
  4. **متوسط وقت الإصلاح** — «—» without closed work orders; «الهدف n س» (✓ when met) or «لم يُحدد هدف».
- **Content:** design A's two columns — worklist on the start/right side, side column on the end/left.
  - **Worklist:** header always; the empty message is inside the table. Status chip shows «بانتظار قطع غيار» when flagged; cost «لم يُسعّر» when there's no quotation/invoice.
  - **«مصروف … حسب الفرع»:**
    - The summary bar is always drawn (paid / approved-unpaid / remaining) with its legend; «المتبقي —» without a month budget.
    - **Every active branch** is listed (0 when no spend). The controller now builds this from all active branches, plus any inactive one with spend so the bars add up.
    - «التقرير ←» opens the report for the same period.
  - **«فواتير بانتظار الاعتماد»:** a count badge (0 = grey), rows, or «مفيش فواتير بانتظار الاعتماد». «كل الفواتير (n) ←» when there are more than 5. «اعتماد» is for Ops only.
  - **«أعطال متكررة»:** rows with «استبدال؟» (hint only), or «مفيش أعطال متكررة».
  - The pending-invoices and recurring cards share the same min height.
- Metric definitions, routes and policies are unchanged; every number still comes from `IMaintenanceMetricsService`.

### Other maintenance pages
- **«الفروع والأصول»:**
  - The data-quality line is always shown: the warning when there are gaps, otherwise «كل أوامر العمل المقيّمة (n) مرتبطة بأصول» or «لا توجد أوامر عمل مقيّمة في الفرع بعد».
  - **«الصيانة الدورية»** is shown as a disabled tab with «قريبًا».
- **Report:**
  - All 5 KPI cards always show a value («—» when none).
  - Each change line is «عن الفترة السابقة: —» without previous data; the SLA target line is «لم يُحدد هدف» when unset.
  - The chart card shows «لا يوجد مصروف معتمد في آخر 6 شهور» instead of disappearing.
  - The by-category, by-branch, suppliers, top-3 and «توصيات» cards are always present with empty states. The by-branch list now holds every active branch (0 included).
  - The single "no spend in this period" box was removed.
- **Invoices page:** already fixed (stat boxes + table always) — no change.

### Dev-only demo data — `Persistence/MaintenanceDemoSeeder.cs`
- **Triggered only** by `--seed-maintenance-demo=true` (or bare `--seed-maintenance-demo` as the last argument). Hooked in `Program.cs` right after `builder.Build()`; the app **exits** after seeding and never starts the web host.
- **Refuses (exit code 2) unless** all of these hold:
  1. the environment is `Development`;
  2. the server is local (localhost / . / (local) / 127.0.0.1 / this machine / (localdb));
  3. server + database **differ from `appsettings.json`'s `DefaultConnection`** — treated as production, so the demo must target a copy with another database name;
  4. no `MaintenanceDemo:ProductionMarkers` substring (default site4now / smarterasp / winhost) appears in the server or database name;
  5. no pending EF migrations — it never migrates;
  6. not seeded before (suppliers with Notes `[demo]`).
- **Writes:**
  - People and departments:
    - 6 branches (الدقي، المعادي، مدينة نصر، التجمع، الزمالك، حلوان; codes DOK/MAA/NSR/TGM/ZAM/HLW), each with a demo BranchManager (`demo.bm1..6@raqib.local`);
    - `demo.maintenance@raqib.local` (MaintenanceManager, set as manager of «الصيانة» — any other manager of that department is detached, a warning is logged);
    - `demo.operations@raqib.local` (OperationsManager);
    - password `Demo#2026Raqib` (dev only);
    - «الصيانة» created if missing, `IsMaintenance = 1`; ticket type «صيانة».
  - Master data:
    - 4 external suppliers + the internal technician;
    - 11 assets (the DOK display fridge has 3 work orders in 90 days → recurring + حرج).
  - Settings and budget:
    - repair target 24 h and SLA target 90% (only when empty);
    - a 60,000 SAR budget for this month.
  - Work orders — **26**:
    - 10 closed, spread over ~160 days (6-month chart, SLA %, average repair time);
    - stage 8 ×1, stage 7 ×2, stage 6 ×1 (invoice +12% with a reason, pending);
    - stage 5 ×4: an overdue urgent, waiting for parts, «بدون تكلفة», and a branch-rejected/reopened one;
    - stage 4 ×2 nominated, stage 3 ×2 (one with a rejected quotation), stage 2 ×2 (one overdue urgent), stage 1 ×2.
  - Tickets, status logs, stage logs, 2 quotations per priced work order (chosen + alternative), invoices (pending / approved / paid, numbers `DEMO-33xx`, file = the placeholder logo) and approval-log rows. Several work orders opened more than 7 days ago are still open (the week-over-week line).
- **Command** (PowerShell, from the solution folder; the database must be a migrated **copy**):
  ```
  dotnet ef database update --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi --connection "Data Source=localhost\SQLEXPRESS;Initial Catalog=BranchAuditDb_Demo;Integrated Security=True;Encrypt=False;TrustServerCertificate=True"
  $env:ASPNETCORE_ENVIRONMENT = 'Development'
  dotnet run --project src/BranchAudit.WebApi --no-launch-profile -- --ConnectionStrings:DefaultConnection="Data Source=localhost\SQLEXPRESS;Initial Catalog=BranchAuditDb_Demo;Integrated Security=True;Encrypt=False;TrustServerCertificate=True" --seed-maintenance-demo=true
  ```
  To view the result, run the app against the same database (same `--ConnectionStrings:DefaultConnection=…`, without the flag) and sign in as `demo.maintenance@raqib.local`.

### Files
- `Views/MaintenanceHome/Index.cshtml` (rewritten)
- `Controllers/MaintenanceHomeController.cs` (all active branches in the spend list)
- `Views/MaintenanceBranches/Index.cshtml`
- `Views/MaintenanceReports/Index.cshtml`, `Services/MaintenanceReportService.cs` (all active branches in by-branch)
- `Persistence/MaintenanceDemoSeeder.cs` (new), `Program.cs` (flag hook)
- `SharedResource.en.resx` (+26)

Build 0/0; no model change.

### Checklist (not run)
1. **Empty database** (all 4 scripts applied, no work orders): the home has exactly design A's layout.
   - Top line with «—».
   - Greeting + ring «—» + «مفيش حاجة مستنياك دلوقتي».
   - 4 cards showing 0 / 0 / 0 ر.س / «—», each with its sub-line.
   - Empty worklist row; every active branch at 0 with the empty summary bar + legend.
   - The invoice badge at 0 with its message; «مفيش أعطال متكررة».
   - No gaps or collapsed cards.
2. **With demo data:** the same blocks fill in the same places. The DOK fridge shows in «أعطال متكررة»; the budget % shows on the month view; «+n عن الأسبوع الماضي» shows.
3. **Desktop ≥ 1280 px:** greeting + 4 cards in one row (1.5fr + 4×1fr). Tablet: greeting full width + 2×2. Phone: stacked.
4. **Themes:** dark and light both readable (tokens). The greeting card stays dark green in light mode.
5. **«الفروع والأصول»:** the «الصيانة الدورية» tab is disabled with «قريبًا»; the data-quality line is always there.
6. **Report on an empty period:** all cards and sections present, with «—» / empty messages, and «مفيش توصيات للفترة دي».
7. **Seeder refusals** (exit code 2):
   - without the flag → normal start;
   - with the flag and `ASPNETCORE_ENVIRONMENT=Production`;
   - with the appsettings.json database;
   - with a remote server or a site4now server;
   - with pending migrations;
   - a second run on the same database.

## 2026-10-06 — Shared role-home header `_HomeHeader` (fix: reversed Maintenance hero row) — partly verified
- **Cause:** site.css `.bh-greet { order: 1 }` (BranchHome's mobile stacking rule) applied to the Maintenance greeting card too, so it was placed after the 4 cards (order 0) → far left in RTL; the 1.5fr track went to «أوامر عمل مفتوحة», and the narrow greeting wrapped and stretched the row.
- **Fix — reuse:** new shared partial `Views/Shared/_HomeHeader.cshtml` + `Models/HomeHeaderModel.cs` (greeting card `.bh-greet` + `.bm-ring`, KPI cards `.bh-card .bh-kpi`), extracted verbatim from Dashboard/BranchHome.
  - **BranchHome** now renders its hero through it (`Variant = BranchHome`).
  - **Maintenance home** uses `Variant = Row`: site.css `.bh-hero--row` resets the order (greeting first = right in RTL); `1.5fr repeat(4,1fr)` at xl, greeting full width + 2×2 at md, stacked on phones. At xl only, the ring is 72px and the heading 1.125rem, so the greeting stays on one line. The action line shows the top 2 items + «+n», clamped to 2 lines, with the full list in the tooltip.
  - The Maintenance side cards and worklist now use BranchHome's `.bh-card / .bh-card-head / .bh-card-title / .bh-count / .bh-link / .bh-empty`, plus a title row «لوحة الصيانة» (text-lg font-black, like BranchHome).
- **Future role homes must use `_HomeHeader`.**
- **Verified** (temporary Development-only preview page with fake view models, no database, headless Chrome; the page is now deleted):
  - At 1600px dark, BranchHome's original markup and the partial render pixel-identically; the Maintenance greeting is on the right at 1.5fr.
  - At 1024px: greeting full width + 2×2.
- **Not verified:** the final 1600px look after the last tweak (smaller ring/heading, 2-item action line), light theme for the Maintenance home, and true 390px (headless Chrome clamps the width at ~500px; re-check with an iframe or device emulation).

## 2026-10-07 — Settings page: real read-only view for non-editors

**Request:** on `MaintenanceSettings/Index`, viewers who can't edit (MaintenanceManager, QM, CEO — no `ApproveMaintenanceSpend`) should see plain values, not disabled inputs that look editable, and no save buttons. Server-side checks unchanged.

**Built:** `Views/MaintenanceSettings/Index.cshtml` only. The SLA/VAT/targets card is now built from one field list through a local Razor function. When `!CanEdit` it renders a `<div>` (no `<form>`, no «حفظ») with each value as bold text (`—` for an empty optional target). When editable, it renders the same number inputs as before. The budget table was already text-only for viewers; its "leave empty to cancel" hint is now hidden for them too. The unused `disabled:opacity-70` was removed from the field class. No new resx keys.

**Build:** 0/0. **Not verified:** the rendered page as each role (the app was not run — the config points at production).

## 2026-10-07 — Bug: ticket routed to maintenance got no work order → department flags + backfill

**Report:** a ticket created after the phase-1 build and routed to maintenance reached the MaintenanceManager, but no work order was created.

**Investigation (no DB access):**
- The only code path that routes a ticket to a department is `TicketsController.Create` (POST); it calls `IWorkOrderService.AttachIfMaintenanceAsync`, whose single condition is `department.IsMaintenance`. No try/catch; ticket + work order share one `SaveChangesAsync`. Audit-generated tickets never get a department; there is no edit/re-route action.
- `IsMaintenance` was only ever set by the `AddMaintenanceFoundation` data step, by exact name «الصيانة», once. Nothing in the UI could set it; `RoleDepartmentMapping` auto-created «الصيانة» **without** it.
- **Most likely cause:** the ticket was routed to «فريق الصيانة» (still managed by the MaintenanceManager, §5.4 not done yet) — unflagged → no work order. Alternative: «الصيانة» created after the script ran / name mismatch. Read-only diagnostic SQL was given to the user.

**Decisions (user, 2026-10-07):** backfill SLA from the backfill moment, record it on the work order; backfill only Open/InProgress/Reopened; QM + Ops run it, preview then confirm; re-routed «فريق الصيانة» open tickets get work orders via the backfill (§5.4 rewritten); one department per flag, conflicting save rejected (never moved); employee whose role has no flagged department is saved without one + warning; radio group «دور القسم في النظام» (عادي / قسم صيانة / قسم تشغيل / قسم جودة).

**Built:**
- **Flags:** `Department.IsOperations`, `Department.IsQuality` (+ existing `IsMaintenance`), computed `SystemRole` (`DepartmentSystemRole` enum, Domain). DB: filtered unique index per flag, CHECK at most one flag per department. Departments Create/Edit: `_SystemRolePicker` radio (`.as-seg`); a second holder is rejected with ««قسم صيانة» الحالي هو «X» — شيل العلامة منه الأول…»; saving an active flagged department re-points the matching roles' members (`DepartmentId` only — never `ManagedDepartmentId`). List shows a role badge.
- **No name lookups left** (before → after):
  - `RoleDepartmentMapping.DepartmentNameFor` + `GetOrCreateDepartmentIdAsync` (find by `Name ==`, create if missing) → `SystemRoleFor` + `ResolveAsync` (single active flagged department, never creates) + `WithSystemRole` / `RolesFor` / `LabelAr`.
  - `EmployeesController.Create`/`Update` → `ResolveAsync`; no flagged department → saved without one + `ToastError` warning.
  - `DbSeeder.SyncEmployeeDepartmentsAsync` → `ResolveAsync`; missing flag → user left unchanged (not cleared). (Still not called from `Program.cs` — stale item 28.)
  - `MaintenanceDemoSeeder` → finds by `IsMaintenance`; with none it creates «الصيانة (تجريبي)» flagged (dev only).
  - `sql/SyncEmployeeDepartmentsByRole.sql` → no inserts, joins on the flags, PRINTs the count.
  - Kept: the duplicate-name validation in `DepartmentsController` (input check, not a lookup), sorting by name, Id→name display maps, example names in comments.
- **Warnings:** `Services/DepartmentSetupService` (`IDepartmentSetupService`): no active «قسم صيانة»; it has no active manager; an active MaintenanceManager manages an unflagged department (this bug); no active «قسم تشغيل»/«قسم جودة». Departments/Index shows all; MaintenanceHome shows the maintenance ones to QM/Ops/MaintenanceManager (not CEO), with a Departments link (or «تواصل مع مدير الجودة») and, for QM/Ops, «N تذكرة … مالهاش أمر عمل» → backfill.
- **Backfill:** `WorkOrdersController.Backfill` (GET preview) / `ConfirmBackfill` (POST, antiforgery), new policy `BackfillWorkOrders` (QM + Ops). Candidates = `IWorkOrderService.BackfillCandidates()`: ticket's department `IsMaintenance`, status Open/InProgress/Reopened, no `WorkOrders` row. Confirm posts the previewed ids, re-filters them through the same query, creates stage-1 work orders via the shared `AddStageOneAsync` (`IsBackfilled = true`, SLA from now, stage-log note «أمر عمل منشأ لاحقًا…»), one save, then notifies the maintenance handler. Ticket status untouched. Details shows «منشأ لاحقًا». Link on WorkOrders/Index for QM/Ops.
- **Migration** `20261007151031_AddDepartmentSystemFlags` (read and checked): 3 `AddColumn` (incl. `WorkOrders.IsBackfilled`), 3 filtered unique indexes, CHECK, plus a hand-added data step — one-time name convenience, each flag only if none set and exactly one active department has the name; PRINTs per flag (maintenance: «already set on X (by AddMaintenanceFoundation)» / «set now by name» / «NOT SET — mark it on the Departments page»). `AddMaintenanceFoundation` left unchanged. Export: **`sql/AddDepartmentSystemFlags.sql`** (idempotent; needs the four 2026-10-06 scripts first). `has-pending-model-changes`: none.
- `SharedResource.en.resx`: 37 keys. Settings read-only view: see the earlier 2026-10-07 entry (already done).

**Files:** Domain `Enums/DepartmentSystemRole.cs` (new), `Entities/Department.cs`, `Entities/WorkOrder.cs`; Infrastructure `Configurations/TicketConfiguration.cs` (DepartmentConfiguration), `Configurations/MaintenanceConfigurations.cs`, `Migrations/20261007151031_AddDepartmentSystemFlags*.cs`, snapshot; WebApi `Services/RoleDepartmentMapping.cs`, `Services/DepartmentSetupService.cs` (new), `Services/WorkOrderService.cs`, `Controllers/DepartmentsController.cs`, `EmployeesController.cs`, `WorkOrdersController.cs`, `MaintenanceHomeController.cs`, `Authorization/Policies.cs`, `Program.cs`, `Models/DepartmentsViewModels.cs`, `Models/MaintenanceViewModels.cs`, `Views/Departments/{Index,Edit,_SystemRolePicker}.cshtml`, `Views/WorkOrders/{Backfill,Index,Details}.cshtml`, `Views/MaintenanceHome/Index.cshtml`, `Persistence/DbSeeder.cs`, `Persistence/MaintenanceDemoSeeder.cs`, `Resources/SharedResource.en.resx`; `sql/AddDepartmentSystemFlags.sql` (new), `sql/SyncEmployeeDepartmentsByRole.sql`; §5.4 + GO-LIVE steps 3–5 of this file.

**Build:** 0 warnings / 0 errors. **Not verified:** nothing was run against any database and the app was not started — the pages, the radio group, the conflict message, the warnings, the backfill preview/confirm and the migration's PRINTs are all unverified. The runbook for the user is §5.4 (+ GO-LIVE 3–5).

## 2026-10-07 — QualityManager can approve/reject quotations + invoices (decision 2 changed) — NOT VERIFIED

**Request:** give the QualityManager the same quotation/invoice approve-reject rights as the OperationsManager. Either one decides, and one decision is enough. «مدفوعة» and settings/budget stay Ops-only. Guard against double action on the server. Show who approved and in which role. Use role-neutral labels.

**Policies:**

| Policy | Before | After |
|---|---|---|
| `ApproveMaintenanceSpend` | OperationsManager | OperationsManager **or** QualityManager — approve/reject quotations + invoices, the approval queue |
| `ManageMaintenanceFinance` *(new)* | — | OperationsManager only — `MaintenanceApprovals/MarkPaid`, `MaintenanceSettings/Update` + `SetBudget`, the settings page's `CanEdit` |

Ops keeps exactly its old rights. The MaintenanceManager, CEO and SystemAdmin are in neither policy. No other policy or role changed.

**Double-action guard (`MaintenanceApprovalsController`):**
- Every Approve/Reject/ApproveInvoice/RejectInvoice first runs the usual scoped load + status check. If the row is no longer waiting, the refusal explains why.
- It then opens a transaction and **claims** the row with a conditional `ExecuteUpdate` (`… SET Status = X WHERE Id = @id AND Status = Nominated` / `PendingApproval`). The rest of the decision (log, stage move, other quotations → NotSelected) is saved, then committed.
- SQL Server keeps that row lock until commit. A simultaneous second decision waits, matches 0 rows, rolls back, and is refused.
- Refusal toast: «تم اتخاذ القرار بالفعل — اعتمده/رفضه: {name} · {role} ({time}). مفيش إجراء مطلوب منك.» The name and role come from the latest Approved/Rejected `MaintenanceApprovalLog` row. If there is none, the old «… مش بانتظار الاعتماد.» message is used.
- An invoice that was rejected and then resubmitted is `PendingApproval` again, so it can be decided again (a new submission).

**Logging the role:** `MaintenanceApprovalLog.ActorRole` and the stage log use the new `WorkOrderService.ApproverRole(User)`: Ops if the user has that role, else QualityManager. The generic `ActorRole` order would log a QM+MaintenanceManager account as the MaintenanceManager.

**«اعتمده / رفضه: {name} · {role}»:**
- `IWorkOrderService.GetDecisionsAsync(entity, ids)` returns the latest Approved/Rejected log per id, as a `MaintenanceDecision` record.
- It is shown on the quotation cards in `WorkOrders/Details` (time included), the invoice rows in `WorkOrders/Details` and the status cell on `MaintenanceInvoices/Index`.
- The line is shown only when the logged action matches the current status: Approved/Paid → اعتمده, Rejected → رفضه. Old resolve-form invoices have no log, so no line.
- The approval queue's «سجل الاعتمادات» already showed name · role.

**Notifications:** `NotifyOperationsManagersAsync` → `NotifyApproversAsync`. It notifies active OperationsManagers **and** QualityManagers when a quotation is nominated or an invoice is submitted/resubmitted. Each user is notified once.

**Where the approve/reject buttons are (all gated by `ApproveMaintenanceSpend`, so QM now gets them too):**
- `MaintenanceApprovals/Index`: «اعتماد» + «رفض» (reason required) on every pending quotation and pending invoice. The sidebar item «اعتماد الصيانة» (الصيانة group) and its badge follow the same policy.
- `WorkOrders/Details`: «اعتماد» + «رفض» on the nominated quotation at stage 4. Pending invoices show a «مراجعة الفواتير المعلقة ←» link to the queue. As before, there are no inline invoice buttons there.
- `MaintenanceInvoices/Index`: «مراجعة» link on pending rows (to the queue). «تسجيل كمدفوعة» is now `CanMarkPaid` (Ops only).
- `MaintenanceHome/Index`: «اعتماد» on the pending-invoices card (there was never a «رفض» there). Also the «N طلبات بانتظار اعتمادك» action line and the stat-card link to the queue.
- `WorkOrders/Details` «تسجيل كمدفوعة» → `CanMarkPaid` (Ops only). The home spend card's "set the budget" link → `CanManageFinance` (Ops only).

**Role-neutral labels:**
- Home stat card «بانتظار اعتماد مدير التشغيل» → «بانتظار الاعتماد». The home invoice chip «بانتظار مدير التشغيل» → «بانتظار الاعتماد».
- Work-order details: «العرض المرشح بانتظار الاعتماد.», «… ورشّح عرضًا واحدًا للاعتماد …», «ترشيح العرض ده وإرساله للاعتماد؟», «الإغلاق موقوف لحد اعتماد كل فواتير أمر العمل.».
- Toasts: «تم ترشيح عرض السعر وإرساله للاعتماد.», «تم رفع الفاتورة وإرسالها للاعتماد.», «مينفعش تقفل أمر العمل قبل اعتماد كل فواتيره.».
- The queue subtitle adds «قرار واحد يكفي — من مدير التشغيل أو مدير الجودة، أيهما أسبق.».
- «للعرض فقط — التعديل لمدير التشغيل.» on the settings page is unchanged and still correct.
- Caveat: the resx key «بانتظار الاعتماد» is shared with Assessments and its English is "Awaiting release". The English home card therefore reads "Awaiting release". This was already true for the invoice status label. It was left unchanged so the Assessments text does not change.

**Files:** `Authorization/Policies.cs`, `Program.cs`, `Controllers/MaintenanceApprovalsController.cs`, `MaintenanceSettingsController.cs`, `MaintenanceInvoicesController.cs`, `MaintenanceHomeController.cs`, `WorkOrdersController.cs`, `TicketsController.cs` (toast text), `Services/WorkOrderService.cs` (`NotifyApproversAsync`, `GetDecisionsAsync`, `ApproverRole`, `MaintenanceDecision`), `SidebarDataService.cs` + `MaintenanceMetricsService.cs` (comments), `Models/MaintenanceViewModels.cs` (`Decision`, `CanMarkPaid`, `CanManageFinance`), views `MaintenanceApprovals/Index`, `WorkOrders/Details`, `MaintenanceInvoices/Index`, `MaintenanceHome/Index`, `MaintenanceSettings/Index` (comments), `Resources/SharedResource.en.resx` (7 keys renamed, 5 added, 2 dead keys removed). No migration.

**Build:** 0 warnings / 0 errors. **Not verified:** the app was not started and nothing ran against any database (user's instruction). The concurrency guard relies on SQL Server row locking under READ COMMITTED and was reasoned, not tested.

**Checklist (for the user):**
1. QM approves a nominated quotation → stage 5, log row «… · مدير جودة». Ops opens the queue: the quotation is gone. Ops reposts the old form (stale tab / back button) → toast «تم اتخاذ القرار بالفعل — اعتمده: {QM} · مدير جودة …», nothing changes.
2. Ops rejects an invoice (reason) → it goes back to the MaintenanceManager. QM approves it from a stale tab → refused with «رفضه: {Ops} · مدير التشغيل». The invoice row on `MaintenanceInvoices` shows «رفضه: …».
3. QM: no «تسجيل كمدفوعة» on the invoices page or work-order details. A forged POST to `MaintenanceApprovals/MarkPaid` → AccessDenied. The settings page is read-only. Forged POSTs to `MaintenanceSettings/Update` / `SetBudget` → AccessDenied.
4. MaintenanceManager: no «اعتماد الصيانة» in the sidebar, no buttons. A forged POST to `MaintenanceApprovals/Approve` / `ApproveInvoice` → AccessDenied.
5. Ops: everything works as before (approve, reject, paid, settings, budget).
6. QM: sidebar «الصيانة» → «اعتماد الصيانة» with the badge count. QM receives the «عرض سعر/فاتورة بانتظار اعتمادك» notifications.
7. Two browsers (QM + Ops) on the same pending quotation, click «اعتماد» at the same time → exactly one succeeds, the other gets the «تم اتخاذ القرار بالفعل» toast, and there is one Approved log row.

## 2026-10-08 — New shared metrics for the Operations Manager home (NOT RUN)

Added to `IMaintenanceMetricsService`, the one place maintenance numbers are computed:

| Member | What it returns |
|---|---|
| `AwaitingQuotations(scope)`, `AwaitingInvoices(scope)` | The rows behind `AwaitingOperationsAsync`, which now counts these two. |
| `ApprovedUnpaidInvoices(scope)`, `ApprovedUnpaidAsync` | **Maintenance** invoices that are Approved but not Paid, of any date. Old resolve-form invoices are left out because they were never a payment queue. |
| `ApproverDecisionHoursAsync(userId, from, to)` | Average hours for the user's own quotation/invoice approve/reject logs in the period. Each decision is measured from the latest submission log at or before it: Nominated for a quotation, Submitted or Resubmitted for an invoice. |
| `MonthEndProjection(spend, today)` | Spend ÷ day of the month × days in the month. Null for the first 3 days. Used for «تقدير آخر الشهر». |

Used by `OperationsHomeService` and `DecisionInboxService`. Page details: `dashboards.md` → "2026-10-08".

## 2026-10-08 — Maintenance-type tickets auto-routed (pointer)

`TicketType.IsMaintenance` («نوع صيانة») + migration `AddTicketTypeMaintenanceFlag` (GO-LIVE step 3, script 6). Audit-generated tickets of that type are routed to the `IsMaintenance` department at creation and get their stage-1 work order through the same `IWorkOrderService.AttachIfMaintenanceAsync` (via `ITicketWorkOrderHook`); Tickets/Create pre-selects the department client-side. New `IDepartmentSetupService` warnings: no maintenance type flagged; open maintenance-type tickets without a department. Full entry: `tickets.md` → "2026-10-08". Build 0/0; not run, not applied.


## 2026-10-09 — Positions plan phase 2: role checks replaced by permissions

Every "is this user role X" decision in this area now asks for a permission (positions plan, `permissions.md` → "Phase 2" has the full table). In short: a "branch manager" = holder of `ViewBranchHome` (own-branch tickets, resolve, no branch picker, branch-manager lists, stage-7 notifications); ticket items in «مهامي» = holders of `ResolveTickets`; "the MaintenanceManager" for ticket→work-order redirects = holds `ViewMaintenance` but not `ViewTickets`; maintenance approvers = holders of `ApproveMaintenanceSpend`; stage-8 / branch-without-manager notifications = holders of `ValidateTickets`; group-visit results = holders of `DecideVisitGroups`; manual grading = holders of `ManageAssessments` (adds Ops — flagged). Handler rule unchanged: department tickets → `ManagedDepartmentId`. Stored `ActorRole` text in logs is unchanged (legacy). Build 0/0, **not run**.

## 2026-10-10 — Positions plan phases 4–6: scope, hierarchy, «فروعه» routing (pointer)

Built, NOT run; SQL `sql/AddUserBranchesAndEscalations.sql` not applied (after `SeedDefaultPositions.sql`).
- **Branch tickets' handler = EVERY ResolveTickets holder whose «فروعه» (UserBranch ∪ ManagedBranchId) contains the branch** (was the one branch manager). Stage-7 «تأكيد الاستلام» likewise uses ConfirmMaintenanceWork. First one to resolve/confirm wins (conditional UPDATE claim); the second is refused with the first one's name.
- Ticket / visit / audit / visit-group lists and pages follow the permission's scope (`IOrgScopeService.ScopeAsync`).
- Escalation of missed visits and overdue tickets/tasks (1/3/7 days, `EscalationService`), and approval routing (quotations, invoices, stage-8 close notices → the nearest covering approver above the requester), both through `IHierarchyResolver`.
- The employee form's «فروعه» picker is a multi-select; the branch manager is assigned only on the Branches screen.
Full details, the routing-point table (R1–R9), the smoke test and behaviour changes: `permissions.md` → "Phases 4–6".
