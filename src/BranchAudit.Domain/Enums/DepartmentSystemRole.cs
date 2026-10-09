namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-10-07: «دور القسم في النظام» — what a department is to the system, chosen on the Departments
/// screen. Not a column: it is read/written through Department.IsMaintenance/IsOperations/IsQuality
/// (Department.SystemRole), at most one flag per department and at most one department per flag
/// (filtered unique indexes + a CHECK constraint). Replaces every lookup of a department by its name.
/// </summary>
public enum DepartmentSystemRole
{
    None = 0,
    Maintenance = 1,
    Operations = 2,
    Quality = 3
}
