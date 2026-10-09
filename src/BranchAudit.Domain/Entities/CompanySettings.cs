using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// Company-wide settings — a single row (not per-branch), created lazily the first time a
/// setting is saved (2026-09-26). Currently only the report logo.
/// </summary>
public class CompanySettings : BaseEntity
{
    /// <summary>
    /// Relative URL of the company logo shown in the audit report header (live page + PDF), or
    /// null for "no logo yet" (the report then shows the "شعار الشركة" placeholder). Raster
    /// uploads are stored already normalized to a square transparent PNG (see
    /// CompanyLogoService); SVGs are stored as uploaded after validation.
    /// </summary>
    public string? LogoUrl { get; set; }

    /// <summary>
    /// Relative URL of the watermark image drawn on every page of the PDF export (2026-09-26), or
    /// null for no watermark. Raster uploads are stored as PNG (downscaled to 2000px max); the PDF
    /// fades it to a fixed low opacity at render time. Not used by the on-screen report.
    /// </summary>
    public string? WatermarkUrl { get; set; }

    /// <summary>
    /// Watermark opacity in the PDF, in percent (2026-09-26 — set from the Admin hub; the service
    /// clamps it to 5–60). Defaults to 30, the value tuned with the user's own watermark.
    /// </summary>
    public int WatermarkOpacityPercent { get; set; } = 30;

    /// <summary>
    /// 2026-10-02: show «الزيارة القادمة» (the branch's next scheduled visit) on the Branch Manager's
    /// home page. Off by default so visits stay a surprise unless the company opts in (Admin hub).
    /// </summary>
    public bool ShowNextVisitToBranchManager { get; set; }

    /// <summary>
    /// 2026-10-02: the company's display name, used in the WhatsApp onboarding messages
    /// («اتعملك حساب على رقيب ({company})»). Null = the messages leave the company part out.
    /// </summary>
    public string? CompanyName { get; set; }

    /// <summary>
    /// 2026-10-09 — TEMPORARY «إعادة الزيارة» switch (Admin hub; QualityManager/SystemAdmin). On = a
    /// supervisor may reopen their own completed visit and resubmit it, overwriting the same audit
    /// (AuditsController.Revisit → ResubmitAuditCommand). Off (the default) = the button is hidden
    /// everywhere and the server refuses. See MemoryClaude/visits-audits.md → "2026-10-09".
    /// </summary>
    public bool AllowAuditRevisit { get; set; }
}
