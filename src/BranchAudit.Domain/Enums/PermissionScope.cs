namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-10-09 (positions plan, phase 1): how far a granted permission reaches. Stored as a string on
/// PositionPermission (Own is the zero value and the column default). Phase 1 only STORES it (the seed
/// describes today's behaviour); phase 4 enforces it in the shared access/query services.
/// </summary>
public enum PermissionScope
{
    /// <summary>«خاص» — the user's own items.</summary>
    Own = 0,

    /// <summary>«قسمه» — the user's department.</summary>
    Department = 1,

    /// <summary>«فروعه» — the branches the user is responsible for.</summary>
    Branches = 2,

    /// <summary>«الكل» — everything.</summary>
    All = 3
}
