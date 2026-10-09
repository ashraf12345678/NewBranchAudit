namespace BranchAudit.Domain.Enums;

/// <summary>
/// What a TicketAttachment documents: photos taken when a ticket is first created/reported
/// (2026-09-19 — evidenceImages on TicketsController.Create) vs. photos proving the fix when a
/// Branch Manager resolves it (TicketsController.Resolve, the original and, until this split,
/// only use of TicketAttachment). Existing rows predate this distinction and are backfilled to
/// Resolution — see TicketAttachmentConfiguration.HasDefaultValue.
///
/// IMPORTANT: Resolution must stay the zero value. EF Core treats a property's CLR default (0
/// for any enum, regardless of which member has that value) as a "sentinel" meaning "not
/// explicitly set", and substitutes the column's configured SQL default for it on insert instead
/// of whatever was actually assigned. Resolution is both the intended backfill default AND the
/// zero value here on purpose, so that path is a no-op; if Creation were 0 instead, explicitly
/// setting `Purpose = AttachmentPurpose.Creation` in code would get silently overwritten to
/// Resolution on every insert (caught by EF's own scaffolding warning — do not reorder these).
/// </summary>
public enum AttachmentPurpose
{
    Resolution = 0,
    Creation = 1
}
