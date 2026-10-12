namespace BranchAudit.WebApi.Models;

// ---- Resource: Departments (DepartmentsController) + their positions (PositionsController).
// 2026-10-09 (positions plan, phase 3 — design docs/design/positions-permissions/01): «الأقسام والمسميات».
// SystemAdmin only. Replaces the 2026-09-16 manager picker and the 2026-10-07 «دور القسم في النظام» picker
// (both cancelled by the owner: the manager is the holder of the «مدير القسم» position; IsMaintenance is set
// by SQL only). ----

public class DepartmentsPageViewModel
{
    public List<DepartmentListItem> Departments { get; set; } = new();
    public bool ShowDeleted { get; set; }

    /// <summary>The department open on the right; Id 0 = «على مستوى الشركة» (positions with no department).</summary>
    public DepartmentDetail? Selected { get; set; }

    /// <summary>Every active position (for the «يتبع» select of the position form).</summary>
    public List<PositionOptionRow> ParentOptions { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();

    /// <summary>Setup problems (IDepartmentSetupService) — e.g. no active «قسم صيانة».</summary>
    public List<string> Warnings { get; set; } = new();

    /// <summary>Positions with no department — listed as the «على مستوى الشركة» entry.</summary>
    public int CompanyWidePositionCount { get; set; }
}

public class DepartmentListItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsMaintenance { get; set; }
    public string? ManagerName { get; set; }
    public int EmployeeCount { get; set; }
    public int PositionCount { get; set; }
}

public class DepartmentDetail
{
    /// <summary>0 = «على مستوى الشركة».</summary>
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsMaintenance { get; set; }
    public bool IsCompanyWide => Id == 0;

    /// <summary>The department manager (ApplicationUser.ManagedDepartmentId — kept in sync with the «مدير القسم» position).</summary>
    public string? ManagerName { get; set; }
    public string? ManagerPositionName { get; set; }

    /// <summary>«يتبع» = the manager position's parent.</summary>
    public string? ReportsToName { get; set; }

    public int? ManagerPositionId { get; set; }
    public List<DepartmentPositionRow> Positions { get; set; } = new();
    public List<DepartmentEmployeeRow> Employees { get; set; } = new();
}

public class DepartmentPositionRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public bool IsManager { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSystemAdmin { get; set; }
    public int? ReportsToId { get; set; }
    public string? ReportsToName { get; set; }
    public int EmployeeCount { get; set; }
    public int PermissionCount { get; set; }
}

public class DepartmentEmployeeRow
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? PositionName { get; set; }
    public string? BranchName { get; set; }
    public bool IsActive { get; set; } = true;
    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => p[0]));
}

public class PositionOptionRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? DepartmentName { get; set; }
}

/// <summary>Department option for a dropdown (ticket routing). Unchanged since 2026-09-16.</summary>
public class DepartmentOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
