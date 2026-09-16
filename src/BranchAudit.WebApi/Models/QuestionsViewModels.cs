using BranchAudit.Domain.Entities;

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
    public List<string> ErrorMessages { get; set; } = new();
}

public class CategoryViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<QuestionRowViewModel> Questions { get; set; } = new();
}

public class QuestionRowViewModel
{
    public string Text { get; set; } = string.Empty;
    public decimal Weight { get; set; }
    public bool IsTicketTrigger { get; set; }
    public string? TicketTypeName { get; set; }
    public bool RequiresPhotoOnNegative { get; set; }
}
