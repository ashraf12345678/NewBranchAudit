using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Audits;

/// <summary>
/// 2026-10-09 — TEMPORARY «إعادة الزيارة» (revisit): the supervisor reopens their own completed visit
/// and resubmits it, overwriting the same audit. These are the rules every entry point shares — the
/// buttons (Visits/Calendar, Audits/Report), AuditsController.Revisit (GET/POST) and the re-check inside
/// the resubmit transaction (SubmitAuditCommandHandler) — so they exist once. To remove the feature,
/// see MemoryClaude/visits-audits.md → "2026-10-09".
/// </summary>
public static class AuditRevisitRules
{
    public const string DisabledMessage = "إعادة الزيارة غير متاحة حاليًا.";

    public const string BlockedMessage =
        "لا يمكن إعادة الزيارة: تم بدء العمل على تذكرة ناتجة عنها (تغيّرت حالتها، أو بدأ أمر العمل الخاص بها، أو أُرفق بها عرض سعر أو فاتورة أو دليل).";

    /// <summary>CompanySettings.AllowAuditRevisit — false when no settings row exists yet (the default).</summary>
    public static Task<bool> IsEnabledAsync(IApplicationDbContext db, CancellationToken cancellationToken = default) =>
        db.CompanySettings.AsNoTracking().Select(s => s.AllowAuditRevisit).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Ids of audits (among <paramref name="auditIds"/>) that have at least one auto-created ticket
    /// someone already worked on: status no longer Open, any ticket attachment (evidence) or invoice,
    /// or a work order past stage 1 or with a quotation/invoice. Such an audit can't be revisited.
    /// </summary>
    public static async Task<HashSet<int>> BlockedAuditIdsAsync(IApplicationDbContext db, IReadOnlyCollection<int> auditIds,
        CancellationToken cancellationToken = default)
    {
        if (auditIds.Count == 0)
            return new HashSet<int>();

        var ids = await WorkedOn(db.Tickets
                .Where(t => t.SourceAuditAnswer != null && auditIds.Contains(t.SourceAuditAnswer.AuditId)), db)
            .Select(t => t.SourceAuditAnswer!.AuditId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return ids.ToHashSet();
    }

    /// <summary>2026-10-09: ids of this audit's auto-created tickets that block a revisit (same rule as
    /// <see cref="BlockedAuditIdsAsync"/>) — for Visits/Info, which marks them in its ticket list.</summary>
    public static async Task<HashSet<int>> BlockingTicketIdsAsync(IApplicationDbContext db, int auditId,
        CancellationToken cancellationToken = default)
    {
        var ids = await WorkedOn(db.Tickets
                .Where(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == auditId), db)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        return ids.ToHashSet();
    }

    /// <summary>THE "someone already worked on this ticket" rule: status no longer Open, any attachment
    /// or invoice, or a work order past stage 1 or with a quotation/invoice.</summary>
    private static IQueryable<Ticket> WorkedOn(IQueryable<Ticket> tickets, IApplicationDbContext db) =>
        tickets.Where(t => t.Status != TicketStatus.Open
                           || t.Attachments.Any()
                           || t.Invoices.Any()
                           || db.WorkOrders.Any(w => w.TicketId == t.Id
                                                     && (w.Stage != WorkOrderStage.TicketReceived
                                                         || w.Quotations.Any()
                                                         || w.Invoices.Any())));
}
