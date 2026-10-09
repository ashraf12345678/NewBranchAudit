using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02 (v2): a result classification of an exam («مدير معتمد» 90–100, «مقبول تشغيليًا» 80–89,
/// «غير جاهز» 0–79). Whole-percent ranges: a band holds p when MinPercent ≤ p &lt; MaxPercent + 1 (the
/// top band up to 100 inclusive), so 79.5 is in 0–79. The bands of an exam cover 0–100 with no gaps or
/// overlaps (validated by the builder). A red-line failure forces the lowest RequiresRetake band.
/// RequiresRetake (or a red-line failure) creates one training WorkTask when the result is released.
/// </summary>
public class AssessmentResultBand : BaseEntity
{
    public int AssessmentId { get; set; }
    public Assessment Assessment { get; set; } = null!;

    public int MinPercent { get; set; }
    public int MaxPercent { get; set; }

    public string Label { get; set; } = string.Empty;
    public string? LabelEn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionEn { get; set; }

    public AssessmentBandTone Tone { get; set; } = AssessmentBandTone.Success;
    public bool RequiresRetake { get; set; }
}
