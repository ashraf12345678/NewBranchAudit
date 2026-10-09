using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Departments (DepartmentsController). New 2026-09-16 — lets a manually-created
// ticket be routed to a team (e.g. "الصيانة", "التشغيل") instead of only ever being implicitly
// worked by the ticket's branch manager. AvailableManagerOption is reused from
// BranchesViewModels.cs (same {Id, FullName} shape BranchesController's manager picker already
// uses) rather than declaring a near-duplicate type. ----

public class DepartmentsViewModel
{
    public List<DepartmentRow> Departments { get; set; } = new();

    /// <summary>
    /// Active employees not currently managing another department — offered as the "assign a
    /// manager" dropdown on the create-department form. Unlike a branch (BranchManager-role
    /// only), any role can manage a department — see DepartmentsController.
    /// </summary>
    public List<AvailableManagerOption> AvailableManagers { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();

    /// <summary>2026-10-07: setup problems (IDepartmentSetupService) — e.g. no active «قسم صيانة».</summary>
    public List<string> Warnings { get; set; } = new();
}

public class DepartmentRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public bool IsActive { get; set; }

    /// <summary>2026-10-07: «دور القسم في النظام» (Department.IsMaintenance/IsOperations/IsQuality).</summary>
    public DepartmentSystemRole SystemRole { get; set; }

    /// <summary>Full name of whoever currently manages this department (ApplicationUser.ManagedDepartmentId), if any.</summary>
    public string? ManagerName { get; set; }

    /// <summary>How many employees have this as their DepartmentId (member of) — informational only.</summary>
    public int MemberCount { get; set; }
}

/// <summary>Edit form for a single department (DepartmentsController.Edit/Update) — same
/// diff-and-update manager-reassignment approach as BranchesController.Edit/Update.</summary>
public class DepartmentEditViewModel
{
    public int DepartmentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public bool IsActive { get; set; }

    /// <summary>2026-10-07: «دور القسم في النظام» (Department.IsMaintenance/IsOperations/IsQuality).</summary>
    public DepartmentSystemRole SystemRole { get; set; }

    /// <summary>Id of the employee currently managing this department, if any.</summary>
    public string? CurrentManagerUserId { get; set; }

    public List<AvailableManagerOption> AvailableManagers { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>
/// Minimal {Id, Name} pair for a department dropdown — used by the manual "إنشاء تذكرة جديدة"
/// ticket form (TicketCreateViewModel.Departments). Active departments only. No longer used by
/// EmployeesController (2026-09-19) — department membership there is auto-derived from role via
/// RoleDepartmentMapping, not picked from a dropdown.
/// </summary>
public class DepartmentOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
