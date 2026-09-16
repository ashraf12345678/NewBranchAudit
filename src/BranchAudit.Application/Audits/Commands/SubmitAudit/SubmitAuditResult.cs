namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

public class SubmitAuditResult
{
    public int AuditId { get; set; }

    public decimal TotalScore { get; set; }

    public List<CategoryScoreDto> CategoryScores { get; set; } = new();

    public List<int> GeneratedTicketIds { get; set; } = new();
}

public class CategoryScoreDto
{
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public decimal Score { get; set; }
}
