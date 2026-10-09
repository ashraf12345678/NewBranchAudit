namespace BranchAudit.WebApi.Models;

// ---- Resource: Branches (BranchesController). ----

public class BranchesViewModel
{
    public List<BranchListRow> Branches { get; set; } = new();

    /// <summary>
    /// BranchManager-role users not currently managing any branch — offered as the
    /// "assign a manager" dropdown on the create-branch form (2026-09-15).
    /// </summary>
    public List<AvailableManagerOption> AvailableManagers { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();
}

public class BranchListRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? Code { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Full name of the BranchManager-role user whose ManagedBranchId points at this branch, if any.</summary>
    public string? ManagerName { get; set; }
}

public class AvailableManagerOption
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}

/// <summary>
/// Edit form for a single branch (BranchesController.Edit/Update, 2026-09-15). Lets the
/// name/code/address/city be changed and the manager be reassigned or unassigned — unlike
/// Create's AvailableManagers, this one also includes whoever currently manages this branch
/// so the dropdown doesn't drop the existing assignment.
/// </summary>
public class BranchEditViewModel
{
    public int BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? Code { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }

    /// <summary>Id of the BranchManager-role user currently managing this branch, if any.</summary>
    public string? CurrentManagerUserId { get; set; }

    public List<AvailableManagerOption> AvailableManagers { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>Confirmation page for BranchesController.Delete (2026-09-19).</summary>
public class BranchDeleteViewModel
{
    public int BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ManagerName { get; set; }
    public int AuditsCount { get; set; }
    public int OpenTicketsCount { get; set; }
    public int PendingVisitsCount { get; set; }
}
