using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-03: every number and sentence of the «ملخص تنفيذي — نتيجة تقييم» report of one attempt, in one
/// place (moved out of AssessmentResultsController when the HTML print view became a QuestPDF download —
/// AssessmentReportPdfService draws exactly this model). Snapshots only, via IAssessmentReadService.
/// </summary>
public interface IAssessmentReportBuilder
{
    /// <summary>Null = no such attempt. IsPending = not Graded/Released yet (no score data filled in).</summary>
    Task<AssessmentReportViewModel?> BuildAsync(int attemptId, string? currentUserId, CancellationToken ct = default);
}

public class AssessmentReportBuilder : IAssessmentReportBuilder
{
    private readonly IApplicationDbContext _context;
    private readonly IAssessmentReadService _read;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ICompanyLogoService _company;
    private readonly CompanyOptions _companyOptions;
    private readonly IWebHostEnvironment _env;

    public AssessmentReportBuilder(IApplicationDbContext context, IAssessmentReadService read, UserManager<ApplicationUser> userManager,
        ICompanyLogoService company, IOptions<CompanyOptions> companyOptions, IWebHostEnvironment env)
    {
        _context = context;
        _read = read;
        _userManager = userManager;
        _company = company;
        _companyOptions = companyOptions.Value;
        _env = env;
    }

    public async Task<AssessmentReportViewModel?> BuildAsync(int attemptId, string? currentUserId, CancellationToken ct = default)
    {
        var meta = await _context.AssessmentAttempts.AsNoTracking()
            .Where(t => t.Id == attemptId)
            .Select(t => new { t.Status, t.SubmittedAt, t.Assignment.Assessment.CooldownHours })
            .FirstOrDefaultAsync(ct);
        if (meta is null)
            return null;

        if (meta.Status is not (AssessmentAttemptStatus.Graded or AssessmentAttemptStatus.Released) || meta.SubmittedAt is null)
            return new AssessmentReportViewModel { AttemptId = attemptId, IsPending = true };

        var result = await _read.BuildResultAsync(attemptId, null, managerView: true, ct);
        if (result is null)
            return null;

        var vm = new AssessmentReportViewModel
        {
            AttemptId = attemptId,
            ReferenceNumber = $"ASM-{result.SubmittedAtLocal.Year.ToString(CultureInfo.InvariantCulture)}-{attemptId.ToString("0000", CultureInfo.InvariantCulture)}",
            TakerName = result.TakerName,
            BranchName = result.BranchName,
            ExamName = result.ExamName,
            SubmittedAtLocal = result.SubmittedAtLocal,
            AttemptNumber = result.AttemptNumber,
            MaxAttempts = result.MaxAttempts,
            PassingPercent = result.PassingPercent,
            ScorePercent = result.ScorePercent,
            Passed = result.Passed,
            BandLabel = result.BandLabel,
            BandTone = result.BandTone,
            BandRequiresRetake = result.BandRequiresRetake,
            BandDescription = result.Bands.FirstOrDefault(b => b.IsMine)?.Description,
            RedLines = result.RedLines,
            Bands = result.Bands,
            IssuedAtLocal = AppClock.Now
        };

        vm.Sections = result.Sections.Where(s => s.MaxPoints > 0).Select(s => new ReportSectionRow
        {
            Name = s.Name,
            Score = s.Score,
            MaxPoints = s.MaxPoints,
            Percent = s.Percent,
            RedLineFailed = s.RedLineFailed
        }).ToList();
        // نقاط القوة: أعلى محورين ≥ حد النجاح (المحور اللي فيه إخفاق خط أحمر مش نقطة قوة مهما كانت نسبته)
        vm.Strengths = vm.Sections.Where(s => s.Percent >= vm.PassingPercent && !s.RedLineFailed)
            .OrderByDescending(s => s.Percent).Take(2).ToList();
        // نقاط تحتاج تطوير: تحت حد النجاح (أو فيها خط أحمر)، الأضعف الأول، 3 بالكتير
        vm.Weaknesses = vm.Sections.Where(s => s.Percent < vm.PassingPercent || s.RedLineFailed)
            .OrderBy(s => s.Percent).Take(3).ToList();

        var retake = !result.Passed || result.BandRequiresRetake;
        if (retake && result.AttemptNumber < result.MaxAttempts)
            vm.RetakeAvailableAtLocal = AppClock.ToBusinessTime(meta.SubmittedAt.Value.AddHours(meta.CooldownHours));
        vm.Recommendation = !string.IsNullOrWhiteSpace(result.GraderComment)
            ? result.GraderComment.Trim()
            : GenerateRecommendation(vm, retake);

        vm.SignerName = result.GraderName
            ?? (currentUserId is null ? null : (await _userManager.FindByIdAsync(currentUserId))?.FullName)
            ?? string.Empty;

        // Company: the admin-uploaded logo / saved name first (CompanySettings), then appsettings «Company».
        vm.CompanyName = await _company.GetCompanyNameAsync(ct) ?? NullIfBlank(_companyOptions.Name);
        vm.CompanyLogoUrl = (await _company.GetLogoAsync(includeContent: false, ct))?.Url ?? ExistingWebFile(_companyOptions.LogoPath);
        // Watermark image: the admin's report watermark (Admin hub «علامة مائية للتقارير») when set, else the logo.
        vm.WatermarkImageUrl = ExistingWebFile(await _company.GetWatermarkUrlAsync(ct)) ?? vm.CompanyLogoUrl;
        vm.WatermarkText = NullIfBlank(_companyOptions.WatermarkText) is string w ? UiText.T(w) : null;

        return vm;
    }

    /// <summary>`تقييم {name} {exam date yyyy-MM-dd}.pdf` — the EXAM date (submit time, Cairo), so the same
    /// attempt always downloads under the same name. Characters invalid in Windows file names are dropped
    /// and runs of spaces collapsed.</summary>
    public static string FileName(AssessmentReportViewModel vm)
    {
        var raw = $"تقييم {vm.TakerName} {vm.SubmittedAtLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
        var clean = new string(raw.Select(c => invalid.Contains(c) ? ' ' : c).ToArray());
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean + ".pdf";
    }

    /// <summary>No grader comment → one sentence from the band, the red lines and the weak sections.</summary>
    private static string GenerateRecommendation(AssessmentReportViewModel vm, bool retake)
    {
        var separator = UiLanguage.IsEnglish ? ", " : "، ";
        var weak = string.Join(separator, vm.Weaknesses.Select(s => $"«{s.Name}»"));
        var redLineSections = vm.Sections.Where(s => s.RedLineFailed).Select(s => $"«{s.Name}»").ToList();
        var text = redLineSections.Count > 0
            ? UiText.T("تدريب فوري على {0} بسبب الإخفاق في سؤال «خط أحمر».", string.Join(separator, redLineSections)) + " "
            : string.Empty;

        if (retake)
            text += vm.Weaknesses.Count > 0
                ? UiText.T("تدريب مركّز على {0}، ثم إعادة الاختبار.", weak)
                : UiText.T("تدريب مركّز ثم إعادة الاختبار.");
        else if (vm.Weaknesses.Count > 0)
            text += UiText.T("اجتاز بمستوى «{0}» — يُنصح بتدريب تكميلي في {1}.", vm.BandLabel ?? string.Empty, weak);
        else
            text += UiText.T("أداء متوازن في كل المحاور — يُكتفى بالمتابعة الدورية.");
        return text;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The web path when that file exists under wwwroot (never a broken image), else null.</summary>
    private string? ExistingWebFile(string? webPath)
    {
        if (string.IsNullOrWhiteSpace(webPath) || string.IsNullOrWhiteSpace(_env.WebRootPath)) return null;
        var root = Path.GetFullPath(_env.WebRootPath);
        var full = Path.GetFullPath(Path.Combine(root, webPath.TrimStart('~', '/', '\\').Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full)
            ? "/" + webPath.TrimStart('~', '/', '\\')
            : null;
    }
}
