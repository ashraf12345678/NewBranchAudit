namespace BranchAudit.WebApi.Authorization;

/// <summary>
/// Authorization: names *what actions* a signed-in user may perform. Kept deliberately
/// separate from Data Scope (*which branch data* they see — see Services/IBranchAccessService.cs).
/// Each policy is registered against one or more roles in Program.cs; resource controllers
/// declare [Authorize(Policy = Policies.X)] instead of repeating role lists, so "who can do
/// what" lives in one place instead of being re-decided per role-controller as it was before
/// this refactor (BranchManagerController/SupervisorController/QualityManagerController each
/// hardcoding their own single-role [Authorize(Roles = "...")]).
/// </summary>
public static class Policies
{
    /// <summary>View ticket lists/details for whatever branch(es) are in the caller's data scope.</summary>
    public const string ViewTickets = nameof(ViewTickets);

    /// <summary>
    /// Open a new manually-reported ticket for one's own branch (BranchManager only, 2026-09-15
    /// — the "إنشاء قضية جديدة" quick action on the Branch Manager's home dashboard). Ticket
    /// already had a CreatedManually flag and everything else this needs; there was just no UI
    /// entry point for it yet. Scoped to BranchManager only for now — whether a Supervisor should
    /// also be able to open one is still an open question from `ticket-workflow-assignment-
    /// resolution-closure-rules.md`.
    /// </summary>
    public const string CreateTickets = nameof(CreateTickets);

    /// <summary>
    /// Mark a ticket Resolved (Handler action). BranchManager only. 2026-09-15: replaces the old
    /// CloseTickets — a BranchManager can no longer close a ticket directly, only resolve it and
    /// hand it to QualityManager for validation (see ValidateTickets below).
    /// </summary>
    public const string ResolveTickets = nameof(ResolveTickets);

    /// <summary>
    /// Validate a Resolved ticket (Validator action): approve it (→ Closed) or reject it
    /// (→ Reopened, with feedback). QualityManager only. 2026-09-15.
    /// </summary>
    public const string ValidateTickets = nameof(ValidateTickets);

    /// <summary>Start/submit a branch visit (Audit) and view one's own visit history/reports.</summary>
    public const string SubmitVisits = nameof(SubmitVisits);

    /// <summary>View any visit's full report, for any branch. QualityManager only.</summary>
    public const string ViewAnyVisit = nameof(ViewAnyVisit);

    /// <summary>Create/manage branches.</summary>
    public const string ManageBranches = nameof(ManageBranches);

    /// <summary>Create supervisors and manage their branch assignments.</summary>
    public const string ManageSupervisors = nameof(ManageSupervisors);

    /// <summary>
    /// View every system user regardless of role, and create new employee accounts (assigning
    /// any of the three UserRole roles at creation time). Broader than ManageSupervisors, which
    /// only ever covers Supervisor-role users and their branch assignments.
    /// </summary>
    public const string ManageEmployees = nameof(ManageEmployees);

    /// <summary>Manage audit templates, categories, questions and ticket types.</summary>
    public const string ManageTemplates = nameof(ManageTemplates);

    /// <summary>View the cross-branch dashboard and the admin hub. QualityManager only.</summary>
    public const string ViewDashboard = nameof(ViewDashboard);
}
