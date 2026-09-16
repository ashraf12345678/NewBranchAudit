using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Employees (EmployeesController). New 2026-09-15 — admin: every AspNetUsers
// row regardless of role, plus a single "create employee" form that assigns one of the three
// UserRole roles. Broader than Supervisors (SupervisorsController), which only manages
// Supervisor-role users and their branch assignments. ----

public class EmployeesViewModel
{
    public List<EmployeeRow> Employees { get; set; } = new();

    /// <summary>UserRole enum names, offered as the role &lt;select&gt; on the "add employee" form.</summary>
    public List<string> RoleOptions { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();
}

public class EmployeeRow
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary>First (only, in practice — this app never assigns more than one role per user) role name.</summary>
    public string Role { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    /// <summary>Set only for BranchManager-role rows: the name of the branch they manage, if assigned.</summary>
    public string? ManagedBranchName { get; set; }

    public string RoleLabel => Role switch
    {
        nameof(UserRole.Supervisor) => "مشرف",
        nameof(UserRole.BranchManager) => "مدير فرع",
        nameof(UserRole.QualityManager) => "مدير جودة",
        _ => "-"
    };
}
