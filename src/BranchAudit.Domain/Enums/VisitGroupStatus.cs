namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-10-09: state of a «زيارة مجمّعة» (VisitGroup). Stored as a string; InProgress is the zero
/// value and the column default. «ناقصة» is NOT stored — it is InProgress with a part still not
/// submitted after its date (VisitGroupRules.IsIncomplete), the same way a single visit's «فائتة»
/// is computed from its date and never stored.
/// </summary>
public enum VisitGroupStatus
{
    /// <summary>At least one part not submitted yet — no combined result.</summary>
    InProgress = 0,

    /// <summary>Every part submitted; CombinedScore stored when the last one came in.</summary>
    Completed = 1,

    /// <summary>A QualityManager closed it with the completed parts only («إقفال بالأجزاء المكتملة»);
    /// the parts still missing were cancelled. IsPartial = true.</summary>
    ClosedPartial = 2
}
