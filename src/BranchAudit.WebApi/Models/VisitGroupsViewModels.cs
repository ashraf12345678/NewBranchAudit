using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: VisitGroups (VisitGroupsController) — 2026-10-09 «زيارة مجمّعة»: one branch + date with
// several templates, each a normal Visit ("part") with its own supervisor; one combined result
// (GroupVisitScoring) stored on VisitGroup once every part is in, or when a QualityManager closes it with
// the completed parts. ----

/// <summary>VisitGroups/Details — parts, combined score, tickets across parts, QualityManager decisions.</summary>
public class VisitGroupDetailsViewModel
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public DateOnly ScheduledDate { get; set; }

    /// <summary>RecurrenceType enum name ("None"/"Weekly"/"Monthly").</summary>
    public string RecurrenceType { get; set; } = string.Empty;
    public VisitGroupStatus Status { get; set; }
    public bool IsCancelled { get; set; }

    /// <summary>«ناقصة»: open, a part still not submitted after its date (VisitGroupRules.IsIncomplete).</summary>
    public bool IsIncomplete { get; set; }

    public decimal? CombinedScore { get; set; }
    public bool IsPartial { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedByName { get; set; }
    public DateTime? RescheduledAt { get; set; }
    public string? RescheduledByName { get; set; }
    public string CreatedByName { get; set; } = string.Empty;

    public List<VisitGroupPartRow> Parts { get; set; } = new();
    public List<VisitInfoTicketRow> Tickets { get; set; } = new();

    public int CompletedParts => Parts.Count(p => p.IsCompleted);

    /// <summary>Parts whose template counts toward scoring among the submitted ones (the combined score's base).</summary>
    public int ScoredParts => Parts.Count(p => p.IsCompleted && p.IncludeInScoring);

    // ---- what the viewer may do (every action re-checks server-side) ----
    /// <summary>DecideVisitGroups (QualityManager): «إقفال بالأجزاء المكتملة» / «تأجيل الجزء الناقص».</summary>
    public bool CanDecide { get; set; }

    /// <summary>ManageVisits: delete the occurrence (no part submitted yet).</summary>
    public bool CanCancel { get; set; }

    /// <summary>For the cancel modal: cancellable occurrences of the series from this date on (this one included).</summary>
    public int FollowingCount { get; set; }

    /// <summary>Reschedule form — every Supervisor.</summary>
    public List<SupervisorOption> SupervisorOptions { get; set; } = new();
    public DateOnly Today { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public class VisitGroupPartRow
{
    public int VisitId { get; set; }
    public string TemplateName { get; set; } = string.Empty;
    public bool IncludeInScoring { get; set; } = true;
    public string SupervisorId { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public DateOnly ScheduledDate { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsCancelled { get; set; }
    public int? AuditId { get; set; }

    /// <summary>The part's own Audit.TotalScore (its template alone).</summary>
    public decimal? Score { get; set; }
    public int TicketsCount { get; set; }

    /// <summary>Not submitted, not cancelled — can still be rescheduled while the group is open.</summary>
    public bool IsOpen => !IsCompleted && !IsCancelled;
}
