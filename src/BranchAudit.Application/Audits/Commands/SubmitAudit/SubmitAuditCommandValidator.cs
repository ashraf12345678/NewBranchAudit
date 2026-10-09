using FluentValidation;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

public class SubmitAuditCommandValidator : AbstractValidator<SubmitAuditCommand>
{
    public SubmitAuditCommandValidator()
    {
        RuleFor(x => x.VisitId).GreaterThan(0);
        RuleFor(x => x.VisitDate).NotEmpty();
        RuleFor(x => x.Answers).NotEmpty()
            .WithMessage("لازم تجاوب على الأسئلة قبل الإرسال.");

        RuleForEach(x => x.Answers).ChildRules(answer =>
        {
            answer.RuleFor(a => a.QuestionId).GreaterThan(0);
            // فاليديشن أساسي هنا بس (مش عارف نوع السؤال من غير الداتابيز) — التحقق الكامل
            // (لازم تتملى لسؤال من نوع Count، ومتبقاش موجودة لسؤال YesNo) بيحصل في
            // SubmitAuditCommandHandler اللي عنده كل الأسئلة محمّلة بالفعل.
            answer.RuleFor(a => a.CountValue).GreaterThanOrEqualTo(0).When(a => a.CountValue.HasValue);
            answer.RuleFor(a => a.CorrectionNote).MaximumLength(500).When(a => a.CorrectedOnSite)
                .WithMessage("وصف التصحيح في الموقع لازم يكون 500 حرف أو أقل.");
        });
    }
}
