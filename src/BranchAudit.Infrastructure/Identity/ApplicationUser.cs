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
}
