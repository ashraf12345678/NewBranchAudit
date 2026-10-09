using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-09: where a scored result (Application.Audits.ScoredResults) opens — a single audit's report
/// (Audits/Details) or, for a «زيارة مجمّعة», its group page (VisitGroups/Details). Null when neither id is set.
/// </summary>
public static class ScoredResultLinks
{
    public static string? For(IUrlHelper url, int? auditId, int? visitGroupId) =>
        visitGroupId is int g ? url.Action("Details", "VisitGroups", new { id = g })
        : auditId is int a ? url.Action("Details", "Audits", new { auditId = a })
        : null;
}
