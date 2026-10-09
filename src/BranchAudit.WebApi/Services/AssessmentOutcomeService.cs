using System.Globalization;
using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02 (v2): what happens once an attempt is fully graded — shared by submit (no manual parts),
/// the auto-submit sweep, the QM's «اعتماد وإصدار النتيجة» and the bulk «اعتماد النتائج»:
///   • Finalize: AssessmentScoring.Compute → Apply (sections, total, %, Passed, red line, band
///     snapshot); status Graded, then Released right away when the exam shows results immediately.
///   • Release: ResultReleasedAt + status Released; when the band requires a retake or a red line
///     failed, ONE training WorkTask for the taker (created by whoever assigned the exam, due in 7
///     days, id stored on the attempt so it's never duplicated); the taker is notified (except when
///     they just submitted and see the result on screen).
/// Notifications and tasks never break grading: failures are logged.
/// </summary>
public interface IAssessmentOutcomeService
{
    /// <summary>The attempt with everything grading needs (assignment + exam, sections, questions → parts → options + rubric).</summary>
    Task<AssessmentAttempt?> LoadAsync(int attemptId, CancellationToken ct = default);

    /// <summary>Computes the final result of a fully graded attempt and moves it to Graded / Released. Saves.</summary>
    Task FinalizeAsync(AssessmentAttempt attempt, string? graderUserId, bool takerJustSubmitted, CancellationToken ct = default);

    /// <summary>Releases graded attempts (status Graded) — training tasks + notifications. Saves. Returns how many.</summary>
    Task<int> ReleaseAsync(IReadOnlyList<AssessmentAttempt> attempts, bool notifyTaker, CancellationToken ct = default);
}

public class AssessmentOutcomeService : IAssessmentOutcomeService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly INotificationService _notifications;
    private readonly ILogger<AssessmentOutcomeService> _logger;

    public AssessmentOutcomeService(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        INotificationService notifications, ILogger<AssessmentOutcomeService> logger)
    {
        _context = context;
        _userManager = userManager;
        _notifications = notifications;
        _logger = logger;
    }

    public Task<AssessmentAttempt?> LoadAsync(int attemptId, CancellationToken ct = default) =>
        _context.AssessmentAttempts
            .Include(t => t.Assignment).ThenInclude(a => a.Assessment)
            .Include(t => t.Sections)
            .Include(t => t.Questions).ThenInclude(q => q.Parts).ThenInclude(p => p.Options)
            .Include(t => t.Questions).ThenInclude(q => q.Parts).ThenInclude(p => p.RubricItems)
            .AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == attemptId, ct);

    public async Task FinalizeAsync(AssessmentAttempt attempt, string? graderUserId, bool takerJustSubmitted, CancellationToken ct = default)
    {
        var exam = attempt.Assignment.Assessment;
        var bands = await _context.AssessmentResultBands.AsNoTracking().Where(b => b.AssessmentId == exam.Id).ToListAsync(ct);

        AssessmentScoring.Apply(attempt, AssessmentScoring.Compute(attempt, exam.PassingPercent, bands));
        attempt.GradedAt = DateTime.UtcNow;
        attempt.GradedByUserId = graderUserId;
        attempt.Status = AssessmentAttemptStatus.Graded;
        attempt.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);

        // the person who assigned it hears about it, unless they graded it themselves
        if (graderUserId != attempt.Assignment.AssignedByUserId)
            await NotifyAssignerAsync(attempt, ct);

        if (exam.ShowResultImmediately)
            await ReleaseAsync(new[] { attempt }, notifyTaker: !takerJustSubmitted, ct);
    }

    public async Task<int> ReleaseAsync(IReadOnlyList<AssessmentAttempt> attempts, bool notifyTaker, CancellationToken ct = default)
    {
        var toRelease = attempts.Where(a => a.Status == AssessmentAttemptStatus.Graded).ToList();
        if (toRelease.Count == 0) return 0;

        var now = DateTime.UtcNow;
        foreach (var a in toRelease)
        {
            a.Status = AssessmentAttemptStatus.Released;
            a.ResultReleasedAt = now;
        }
        await _context.SaveChangesAsync(ct);

        foreach (var a in toRelease)
        {
            await CreateTrainingTaskAsync(a, ct);
            if (notifyTaker)
                await _notifications.NotifyAsync(a.Assignment.AssignedToUserId,
                    $"نتيجة امتحان «{a.Assignment.Assessment.Name}» اتعتمدت — تقدر تشوفها دلوقتي",
                    NotificationEntityType.AssessmentAssignment, a.AssignmentId, ct);
        }
        return toRelease.Count;
    }

    /// <summary>
    /// One WorkTask when the released result needs training: red line → «تدريب: {section}», retake band →
    /// «إعادة تدريب قبل إعادة الاختبار». Stored text is Arabic (like every notification/task).
    /// </summary>
    private async Task CreateTrainingTaskAsync(AssessmentAttempt attempt, CancellationToken ct)
    {
        if (attempt.TrainingTaskId is not null || !(attempt.RedLineFailed || attempt.BandRequiresRetake))
            return;
        try
        {
            var assignment = attempt.Assignment;
            var redLineSection = attempt.RedLineFailed
                ? attempt.Sections.OrderBy(s => s.Order).FirstOrDefault(s => s.RedLineFailed)?.NameSnapshot
                : null;
            var title = redLineSection is not null ? $"تدريب: {redLineSection}" : "إعادة تدريب قبل إعادة الاختبار";
            var due = AppClock.Today.AddDays(AssessmentRules.TrainingTaskDays);
            var score = attempt.ScorePercent.ToString("0.#", CultureInfo.InvariantCulture);
            var description = attempt.RedLineFailed
                ? $"اتعملت تلقائيًا من نتيجة امتحان «{assignment.Assessment.Name}» ({score}%): إخفاق في سؤال خط أحمر{(redLineSection is null ? "" : $" في قسم «{redLineSection}»")}. راجع المادة دي وطبّقها عمليًا قبل إعادة الاختبار."
                : $"اتعملت تلقائيًا من نتيجة امتحان «{assignment.Assessment.Name}» ({score}% — {attempt.BandLabel}). أسبوع تدريب عملي قبل إعادة الاختبار.";

            var task = new WorkTask
            {
                Title = title.Length > 200 ? title[..200] : title,
                Description = description,
                AssignedToUserId = assignment.AssignedToUserId,
                CreatedByUserId = assignment.AssignedByUserId,
                CreatedBy = assignment.AssignedByUserId,
                DueDate = due,
                Status = WorkTaskStatus.Pending,
                Target = WorkTaskTarget.Person,
                BatchId = Guid.NewGuid()
            };
            _context.WorkTasks.Add(task);
            await _context.SaveChangesAsync(ct);
            attempt.TrainingTaskId = task.Id;
            await _context.SaveChangesAsync(ct);

            var creator = await _userManager.FindByIdAsync(assignment.AssignedByUserId);
            await _notifications.NotifyAsync(task.AssignedToUserId,
                $"مهمة جديدة من {creator?.FullName}: {task.Title} — مطلوبة قبل {due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
                NotificationEntityType.Task, task.Id, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create the training task of attempt {AttemptId}", attempt.Id);
        }
    }

    /// <summary>«{name} ({branch}) خلّص امتحان «{exam}»: 79.5% — غير جاهز» to whoever assigned it (stored in Arabic).</summary>
    private async Task NotifyAssignerAsync(AssessmentAttempt attempt, CancellationToken ct)
    {
        try
        {
            var assignment = attempt.Assignment;
            var who = await TakerTextAsync(assignment, ct);
            var verdict = attempt.Passed ? "ناجح" : "راسب";
            var message = $"{who} خلّص امتحان «{assignment.Assessment.Name}»: {attempt.ScorePercent.ToString("0.#", CultureInfo.InvariantCulture)}% — {verdict}";
            if (attempt.BandLabel is not null) message += $" ({attempt.BandLabel})";
            if (attempt.RedLineFailed) message += " — إخفاق في خط أحمر";
            if (attempt.AutoSubmitted) message += " (اتسلّم تلقائيًا لما الوقت خلص)";
            if (!assignment.Assessment.ShowResultImmediately) message += " — النتيجة بانتظار اعتمادك";
            await _notifications.NotifyAsync(assignment.AssignedByUserId, message, NotificationEntityType.AssessmentAssignment, assignment.Id, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not notify the assigner of attempt {AttemptId}", attempt.Id);
        }
    }

    internal async Task<string?> TakerTextAsync(AssessmentAssignment assignment, CancellationToken ct)
    {
        var taker = await _userManager.FindByIdAsync(assignment.AssignedToUserId);
        var branch = assignment.BranchIdSnapshot is int b
            ? await _context.Branches.Where(x => x.Id == b).Select(x => x.Name).FirstOrDefaultAsync(ct)
            : null;
        return branch is null ? taker?.FullName : $"{taker?.FullName} ({branch})";
    }
}
