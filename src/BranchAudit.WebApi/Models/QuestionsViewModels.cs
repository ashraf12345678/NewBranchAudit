using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Questions (QuestionsController) — categories/questions/ticket types for a
// selected AuditTemplate. Template *creation* itself lives in TemplatesController (a
// separate top-level resource), but this screen is where a template is selected and where
// its categories/questions/ticket-types are managed, so it keeps the template picker. ----

public class QuestionsViewModel
{
    public int SelectedTemplateId { get; set; }
    public List<AuditTemplate> Templates { get; set; } = new();
    public List<TicketType> TicketTypes { get; set; } = new();
    public List<CategoryViewModel> Categories { get; set; } = new();
    /// <summary>2026-10-02: targets for the «نسخ / نقل» modal (_TransferModal).</summary>
    public List<TransferTemplateOption> TransferTargets { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class CategoryViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public List<QuestionRowViewModel> Questions { get; set; } = new();
}

public class QuestionRowViewModel
{
    /// <summary>2026-09-19 — needed once questions became editable (EditQuestion); wasn't on
    /// this row before since nothing linked to an individual question yet.</summary>
    public int Id { get; set; }
    public string Reference => AuditQuestion.FormatReference(Id);
    public string Text { get; set; } = string.Empty;
    public string? TextEn { get; set; }
    public decimal Weight { get; set; }
    public bool IsTicketTrigger { get; set; }
    public bool IsTaskTrigger { get; set; }
    public string? TicketTypeName { get; set; }
    public bool RequiresPhotoOnNegative { get; set; }
    public SeverityLevel? DefaultSeverity { get; set; }

    /// <summary>QuestionType enum name ("YesNo"/"Count", 2026-09-19).</summary>
    public string QuestionType { get; set; } = "YesNo";
    public decimal? PointsPerUnit { get; set; }
    public decimal? MaxDeduction { get; set; }
}

/// <summary>
/// Edit an existing question (2026-09-19) — same field set as CreateQuestion, just loaded from
/// and saved back onto an existing AuditQuestion instead of creating a new one. Category can be
/// changed too (2026-09-19), within the same template only.
/// </summary>
public class QuestionEditViewModel
{
    public int QuestionId { get; set; }
    public string Reference => AuditQuestion.FormatReference(QuestionId);
    public int TemplateId { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    /// <summary>Categories of the same template — targets for moving the question (2026-09-19).</summary>
    public List<AuditCategory> Categories { get; set; } = new();
    public SeverityLevel? DefaultSeverity { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? TextEn { get; set; }
    public decimal Weight { get; set; }
    public bool RequiresPhotoOnNegative { get; set; }
    public bool IsTicketTrigger { get; set; }
    public bool IsTaskTrigger { get; set; }
    public int? DefaultTicketTypeId { get; set; }
    public bool IsCountQuestion { get; set; }
    public decimal? PointsPerUnit { get; set; }
    public decimal? MaxDeduction { get; set; }
    public List<TicketType> TicketTypes { get; set; } = new();
    /// <summary>2026-10-02: targets for the «نسخ / نقل لقالب آخر» modal (_TransferModal).</summary>
    public List<TransferTemplateOption> TransferTargets { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>2026-10-02: one active template and its listed (AuditRules.NotRetired) categories,
/// serialized into the «نسخ / نقل» modal so it can fill the template → category dropdowns
/// without a round trip. Names are already picked for the UI language.</summary>
public class TransferTemplateOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<TransferCategoryOption> Categories { get; set; } = new();
}

public class TransferCategoryOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
