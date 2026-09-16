namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

public class SubmitAuditAnswerDto
{
    public int QuestionId { get; set; }

    public bool IsChecked { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// URLs of photos already uploaded via the attachment upload endpoint
    /// (see IFileStorageService) before this final submit call.
    /// </summary>
    public List<string> PhotoUrls { get; set; } = new();
}
