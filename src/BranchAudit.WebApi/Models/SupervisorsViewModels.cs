namespace BranchAudit.WebApi.Models;

// ---- Resource: Supervisors (SupervisorsController) — admin: view Supervisor-role users
// (created on EmployeesController) and their active status. Branch assignment
// (EditBranches/UpdateBranches, SupervisorBranchesViewModel/BranchAssignmentRow) was removed
// 2026-09-19 — see SupervisorsController's doc comment; every supervisor can now visit every
// active branch, so there's nothing left to assign. ----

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
}
