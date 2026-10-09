using FluentValidation;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

/// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة»: the same rules as a normal submit (the DI container
/// doesn't hand SubmitAuditCommand's validator to the derived command on its own).</summary>
public class ResubmitAuditCommandValidator : AbstractValidator<ResubmitAuditCommand>
{
    public ResubmitAuditCommandValidator()
    {
        Include(new SubmitAuditCommandValidator());
    }
}
