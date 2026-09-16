using FluentValidation;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

public class SubmitAuditCommandValidator : AbstractValidator<SubmitAuditCommand>
{
    public SubmitAuditCommandValidator()
    {
        RuleFor(x => x.TemplateId).GreaterThan(0);
        RuleFor(x => x.BranchId).GreaterThan(0);
        RuleFor(x => x.VisitDate).NotEmpty();
        RuleFor(x => x.Answers).NotEmpty()
            .WithMessage("لازم تجاوب على الأسئلة قبل الإرسال.");

        RuleForEach(x => x.Answers).ChildRules(answer =>
        {
            answer.RuleFor(a => a.QuestionId).GreaterThan(0);
        });
    }
}
