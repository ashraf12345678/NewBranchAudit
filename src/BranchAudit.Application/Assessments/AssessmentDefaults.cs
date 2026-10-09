using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Assessments;

/// <summary>
/// 2026-10-02 (v2): starting values for a new exam, taken from the company's real paper exam
/// «اختبار الكفاءة والجاهزية التشغيلية لمديري الفروع» (docs/design/assessments/PROMPT-v2-question-types.md).
/// Stored text is Arabic with an optional English twin, like every other user-editable name.
/// </summary>
public static class AssessmentDefaults
{
    /// <summary>90–100 «مدير معتمد», 80–89 «مقبول تشغيليًا», 0–79 «غير جاهز» (requires a retake).</summary>
    public static List<AssessmentResultBand> Bands() => new()
    {
        new AssessmentResultBand
        {
            MinPercent = 90, MaxPercent = 100,
            Label = "مدير معتمد", LabelEn = "Certified manager",
            Description = "مؤهل لتدريب غيره ولفروع أكبر", DescriptionEn = "Ready to coach others and run bigger branches",
            Tone = AssessmentBandTone.Success
        },
        new AssessmentResultBand
        {
            MinPercent = 80, MaxPercent = 89,
            Label = "مقبول تشغيليًا", LabelEn = "Operationally acceptable",
            Description = "متابعة أسبوعية في المحور الضعيف", DescriptionEn = "Weekly follow-up on the weakest area",
            Tone = AssessmentBandTone.Info
        },
        new AssessmentResultBand
        {
            MinPercent = 0, MaxPercent = 79,
            Label = "غير جاهز", LabelEn = "Not ready",
            Description = "أسبوع تدريب عملي + إعادة الاختبار", DescriptionEn = "One week of hands-on training + a retake",
            Tone = AssessmentBandTone.Danger,
            RequiresRetake = true
        }
    };

    public const string FirstSectionName = "القسم 1";
    public const string FirstSectionNameEn = "Section 1";
}
