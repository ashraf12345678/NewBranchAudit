namespace BranchAudit.Domain.Entities;

public class AuditAnswerAttachment
{
    public int Id { get; set; }

    public int AuditAnswerId { get; set; }
    public AuditAnswer AuditAnswer { get; set; } = null!;

    public string FileUrl { get; set; } = string.Empty;

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}
