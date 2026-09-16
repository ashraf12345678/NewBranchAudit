using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Tickets (TicketsController) — replaces BranchManagerViewModels' ticket
// types and QualityManagerViewModels' ticket types, which were identical/near-identical
// duplicates split only by which role controller happened to declare them. ----

public class TicketsViewModel
{
    public List<TicketRow> Tickets { get; set; } = new();

    /// <summary>
    /// Set when Index was reached with a ?severity= filter (2026-09-16, dashboard stat-box
    /// deep links) — null means "all severities". Used by the view to show which filter is
    /// active and offer a way to clear it.
    /// </summary>
    public SeverityLevel? FilterSeverity { get; set; }

    /// <summary>Set when Index was reached with ?openOnly=true (same 2026-09-16 change).</summary>
    public bool FilterOpenOnly { get; set; }
}

public class TicketRow
{
    public int Id { get; set; }
    public string TicketTypeName { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Not rendered directly — used server-side to look up AssignedToName (and, on the Branch
    /// action, always the same branch so it's set once for the whole list).
    /// </summary>
    public int BranchId { get; set; }

    /// <summary>
    /// Always populated now (TicketsController.Index always includes Branch) — the view
    /// decides whether to render the column, since a BranchManager only ever has one branch.
    /// </summary>
    public string BranchName { get; set; } = string.Empty;

    /// <summary>
    /// Full name of the BranchManager-role user whose ManagedBranchId points at this ticket's
    /// branch — the ticket's Handler per the ticket-workflow assignment rules (2026-09-15: every
    /// ticket source currently assigns to the branch's Branch Manager). Null if the branch has
    /// no manager assigned yet.
    /// </summary>
    public string? AssignedToName { get; set; }
}

public class BranchTicketsViewModel
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<TicketRow> Tickets { get; set; } = new();
}

public class TicketDetailsViewModel
{
    public int Id { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string TicketTypeName { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool CreatedManually { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    /// <summary>Same derivation as TicketRow.AssignedToName — the ticket's branch manager, if any.</summary>
    public string? AssignedToName { get; set; }

    /// <summary>Email of the same assigned branch manager, if any.</summary>
    public string? AssignedToEmail { get; set; }

    public string? ResolutionNotes { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedByName { get; set; }

    /// <summary>
    /// Evidence photo URLs attached on Close (2026-09-15 close popup) — TicketAttachment.FileUrl,
    /// relative to wwwroot (e.g. "/uploads/audit-attachments/xyz.png").
    /// </summary>
    public List<string> AttachmentUrls { get; set; } = new();

    public List<TicketStatusLogRow> StatusLogs { get; set; } = new();
}

public class TicketStatusLogRow
{
    public string Status { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; }
    public string? ChangedByName { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Manual ticket creation form (2026-09-15, "إنشاء قضية جديدة" quick action) — BranchManager
/// files it against their own branch (server resolves the branch, no picker needed here).
/// </summary>
public class TicketCreateViewModel
{
    public List<TicketTypeOption> TicketTypes { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

public class TicketTypeOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
