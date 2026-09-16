namespace BranchAudit.WebApi.Models;

// ---- Resource: Supervisors (SupervisorsController) — admin: link Supervisor-role users
// (created on EmployeesController) to the branch(es) they visit (Supervisor 1 -> many
// Branches, via SupervisorBranch). ----

public class SupervisorsViewModel
{
    public List<SupervisorRow> Supervisors { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();
}

public class SupervisorRow
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public List<string> BranchNames { get; set; } = new();
}

public class SupervisorBranchesViewModel
{
    public string SupervisorId { get; set; } = string.Empty;
    public string SupervisorFullName { get; set; } = string.Empty;
    public List<BranchAssignmentRow> Branches { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class BranchAssignmentRow
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? BranchCode { get; set; }
    public bool IsAssigned { get; set; }
}
