using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// Branch Manager's home page (Dashboard/BranchHome). 2026-10-02 redesign
/// (docs/design/branch-manager-home): hero row (greeting + rank, last visit, open tickets, tasks),
/// «مطلوب منك النهارده» (built from IMyWorkService, the same source as «مهامي»), recurring failed
/// items, category scores of the last scored audit, optional next visit, and quick contacts.
/// Built by Services/BranchHomeService — see it for how each field is computed.
/// </summary>
public class BranchHomeViewModel
{
    /// <summary>False when the signed-in user has no ManagedBranchId (or it points at a branch that
    /// no longer exists) — the view shows the "no branch linked" empty state instead of zeros.</summary>
    public bool HasBranch { get; set; }

    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;

    // ---- hero ----
    public string FirstName { get; set; } = string.Empty;

    /// <summary>AppClock.Now before noon → «صباح الخير», else «مساء الخير».</summary>
    public bool IsMorning { get; set; }

    /// <summary>Last / previous scored audit (AuditRules.Scored, newest SubmittedAt first).</summary>
    public decimal? LastScore { get; set; }
    public decimal? PreviousScore { get; set; }
    public DateTime? LastAuditDate { get; set; }
    public decimal? ScoreDelta => LastScore is { } l && PreviousScore is { } p ? Math.Round(l - p, 1) : null;

    /// <summary>1-based rank of this branch's last scored audit among active branches that have
    /// one (ties share a rank); null when this branch has no scored audit.</summary>
    public int? Rank { get; set; }
    public int RankedBranches { get; set; }

    public int OpenTicketsCount { get; set; }
    public int OverdueTicketsCount { get; set; }

    /// <summary>Pending WorkTasks assigned to this user (from IMyWorkService).</summary>
    public int PendingTasksCount { get; set; }
    public int TasksDueTodayCount { get; set; }

    // ---- «مطلوب منك النهارده» ----
    /// <summary>At most <see cref="BranchHomeService.MaxTodoItems"/>, in priority order.</summary>
    public List<BranchHomeTodoItem> Todo { get; set; } = new();

    /// <summary>All items that qualified (before the cap) — the badge and the greeting's «N حاجات».</summary>
    public int TodoTotal { get; set; }

    /// <summary>Done this business week (tickets this user resolved + tasks completed).</summary>
    public int WeekDone { get; set; }

    /// <summary>WeekDone + everything still pending in «مهامي».</summary>
    public int WeekTotal { get; set; }

    public int WeekPercent => WeekTotal == 0 ? 0 : (int)Math.Round(100.0 * WeekDone / WeekTotal);

    /// <summary>True when the user may resolve at least one listed ticket — the page then carries
    /// the existing resolve popup (Tickets/_CloseTicketModal).</summary>
    public bool NeedsResolveModal => Todo.Any(t => t.Action == BranchHomeTodoAction.Resolve);

    // ---- «بنود بتتكرر في فرعك» ----
    public List<BranchRecurringItemRow> RecurringItems { get; set; } = new();

    /// <summary>How many scored audits the dots cover (≤ 5).</summary>
    public int RecentAuditsCount { get; set; }

    /// <summary>A page the viewer may open listing this branch's audits, or null (a BranchManager has
    /// no audit-history page today, so the «كل الزيارات» link is hidden for them).</summary>
    public string? AuditHistoryUrl { get; set; }

    // ---- side column ----
    public List<BranchCategoryScoreRow> Categories { get; set; } = new();

    /// <summary>CompanySettings.ShowNextVisitToBranchManager.</summary>
    public bool ShowNextVisit { get; set; }
    public DateOnly? NextVisitDate { get; set; }

    public List<BranchContactRow> Contacts { get; set; } = new();

    public bool CanCreateTickets { get; set; }

    /// <summary>2026-10-02: «تقييماتي» card + the «آخر امتحان» hero tile (docs/design/assessments/5-bm-home-card.png).
    /// Null when the viewer can't take exams (Policies.TakeAssessments).</summary>
    public BranchAssessmentsCard? Assessments { get; set; }
}

public enum BranchHomeTodoKind
{
    Ticket,
    ReopenedTicket,
    Task,
    /// <summary>2026-10-02: an assigned exam that is late or due within 2 days.</summary>
    Assessment
}

public enum BranchHomeTodoAction
{
    /// <summary>Opens the existing resolve popup (TicketsController.Resolve).</summary>
    Resolve,
    /// <summary>Link to the item's page.</summary>
    View,
    /// <summary>POST to TasksController.Complete.</summary>
    Complete,
    /// <summary>2026-10-02: link to the exam page («ابدأ الامتحان» / «كمّل الامتحان»).</summary>
    StartExam,
    ContinueExam
}

public class BranchHomeTodoItem
{
    public BranchHomeTodoKind Kind { get; set; }
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;

    /// <summary>Meta line parts, joined with « · » in the view.</summary>
    public List<string> Meta { get; set; } = new();

    /// <summary>Reopened ticket: the QualityManager's rejection note.</summary>
    public string? ReopenReason { get; set; }

    /// <summary>The due part of the meta line is shown in danger color.</summary>
    public bool IsLate { get; set; }

    /// <summary>site.css --rgb-* token for the start bar / icon tile.</summary>
    public string ToneVar { get; set; } = "--rgb-info";

    public BranchHomeTodoAction Action { get; set; }
    public string Url { get; set; } = string.Empty;

    public string Icon => Kind switch
    {
        BranchHomeTodoKind.ReopenedTicket => "repeat",
        BranchHomeTodoKind.Task => "clipboard-check",
        BranchHomeTodoKind.Assessment => "graduation-cap",
        _ => "ticket"
    };
}

public class BranchRecurringItemRow
{
    public int QuestionId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;

    /// <summary>Failed in how many of the last <see cref="BranchHomeViewModel.RecentAuditsCount"/> scored audits.</summary>
    public int FailedCount { get; set; }

    /// <summary>One entry per recent scored audit, newest first — true = answered negatively.</summary>
    public List<bool> Dots { get; set; } = new();

    /// <summary>Severity the next negative answer would get when it escalates (TicketSeverityRules);
    /// null when it wouldn't, or the question doesn't open tickets.</summary>
    public SeverityLevel? NextSeverity { get; set; }
}

public class BranchCategoryScoreRow
{
    public string Name { get; set; } = string.Empty;
    public decimal Score { get; set; }

    /// <summary>Score − the same category's score in the previous scored audit; null when it wasn't there.</summary>
    public decimal? Delta { get; set; }

    public ScoreRating Rating => ScoreRating.Of(Score, 0);
}

public class BranchContactRow
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Role / department line under the name.</summary>
    public string Subtitle { get; set; } = string.Empty;

    public string? Tel { get; set; }
    public string? WhatsApp { get; set; }

    /// <summary>site.css --rgb-* token for the avatar + start bar.</summary>
    public string ToneVar { get; set; } = "--rgb-accent";
}
