namespace BranchAudit.WebApi.Models;

// ---- Resource: Templates (TemplatesController) — list/edit/soft-delete of AuditTemplate. ----

public class TemplatesIndexViewModel
{
    public List<TemplateListRow> Templates { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class TemplateListRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? Description { get; set; }
    public int CategoriesCount { get; set; }
    public int ActiveQuestionsCount { get; set; }
    public int AuditsCount { get; set; }
    public bool IncludeInScoring { get; set; } = true;
}

public class TemplateEditViewModel
{
    public int TemplateId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? Description { get; set; }
    public bool IncludeInScoring { get; set; } = true;
    public List<string> ErrorMessages { get; set; } = new();
}

public class TemplateDeleteViewModel
{
    public int TemplateId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int AuditsCount { get; set; }

    /// <summary>Visits on this template with no audit yet — see TemplatesController.Delete.</summary>
    public int PendingVisitsCount { get; set; }
}
