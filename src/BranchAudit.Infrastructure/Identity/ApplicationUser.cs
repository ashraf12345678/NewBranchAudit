using Microsoft.AspNetCore.Identity;

namespace BranchAudit.Infrastructure.Identity;

/// <summary>
/// Extends the standard Identity user with a display name.
/// Role (Supervisor / BranchManager / QualityManager) is handled through
/// the standard AspNetRoles / AspNetUserRoles tables, seeded to match
/// BranchAudit.Domain.Enums.UserRole.
/// </summary>
public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Set only for users in the BranchManager role: the single branch they manage.
    /// </summary>
    public int? ManagedBranchId { get; set; }

    /// <summary>
    /// Which department (team) this employee is a member of, if any — added 2026-09-16. Any role
    /// can belong to a department; this is informational today (shown on the Employees admin
    /// list) and does not by itself grant any permission — see ManagedDepartmentId below for the
    /// field that actually gates ticket resolution.
    /// </summary>
    public int? DepartmentId { get; set; }

    /// <summary>
    /// Set only for the single employee who manages a given department, if any (mirrors
    /// ManagedBranchId). Only this person may resolve a ticket assigned to that department
    /// (Ticket.AssignedToDepartmentId) — see TicketsController.Resolve. Any role can manage a
    /// department, unlike ManagedBranchId which is BranchManager-only by convention.
    /// </summary>
    public int? ManagedDepartmentId { get; set; }

    /// <summary>
    /// 2026-10-09 (positions plan, phase 1): the employee's «المسمى الوظيفي» (Position) — what they may do
    /// comes from its PositionPermission rows (PermissionAuthorizationHandler). Nullable only during the
    /// transition: a user without one falls back to the old role rule (with a logged warning).
    /// </summary>
    public int? PositionId { get; set; }

    // ── 2026-10-02: password onboarding (invite link / temporary password) ──

    /// <summary>
    /// Set when an admin gives the user a temporary password (create or reset). While true, every
    /// request is redirected to Account/ChangePassword (MustChangePasswordMiddleware; the flag rides
    /// in the auth cookie as a claim — see AppUserClaimsPrincipalFactory). Defaults to false so
    /// existing users are unaffected.
    /// </summary>
    public bool MustChangePassword { get; set; }

    /// <summary>UTC time the user last chose their own password (invite link or ChangePassword). Null = never.</summary>
    public DateTime? PasswordSetAt { get; set; }

    /// <summary>UTC time of the last invite / reset link an admin generated for this user.</summary>
    public DateTime? InviteCreatedAt { get; set; }

    /// <summary>Who generated that link (AspNetUsers.Id, not a FK — kept even if that admin is later removed).</summary>
    public string? InviteCreatedByUserId { get; set; }
}
