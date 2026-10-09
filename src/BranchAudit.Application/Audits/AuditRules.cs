using BranchAudit.Domain.Entities;

namespace BranchAudit.Application.Audits;

/// <summary>
/// 2026-10-02: Audit query rules shared by every score aggregate (dashboards, branch rows, the
/// audits list average) — kept here so the rule exists once. Translates to SQL.
/// </summary>
public static class AuditRules
{
    /// <summary>Only audits whose template counts toward scoring (AuditTemplate.IncludeInScoring).
    /// Apply to every query that averages, ranks, charts or picks a "latest score" — NOT to
    /// queries that just list or open audits (report, PDF, History, Audits/Index rows).
    /// 2026-10-09: aggregates no longer call this directly — they read ScoredResults (which uses it), so a
    /// «زيارة مجمّعة» counts once with its combined score and its parts' audits never count on their own.</summary>
    public static IQueryable<Audit> Scored(this IQueryable<Audit> audits) =>
        audits.Where(a => a.Template.IncludeInScoring);

    /// <summary>Categories still shown on Questions/Index and offered as copy/move targets. A
    /// category is "retired" when it has no active question left but some of its questions have
    /// answers — what a move leaves behind (QuestionsController.TransferCategory). It can't be
    /// deleted or re-parented: old reports group and order their answers through it. A brand-new
    /// empty category (no answers anywhere) stays listed.</summary>
    public static IQueryable<AuditCategory> NotRetired(this IQueryable<AuditCategory> categories) =>
        categories.Where(c => c.Questions.Any(q => q.IsActive) || !c.Questions.Any(q => q.Answers.Any()));
}
