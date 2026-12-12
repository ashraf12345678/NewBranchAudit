using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-21, reworked 2026-10-24: «تسجيل الشيفت» (docs/design/sales/sales-entry.png, without the cashier section).
/// The CASHIER of a shift (a user whose position holds EnterSales, scope «فروعه» = their branch) logs that shift at its end.
/// One DailySalesEntry per branch + business day holds up to three SalesShiftEntry rows — one cashier per shift (unique
/// day + shift; another cashier's shift → 403). Only the sales business day can be written (ISalesLookupService.BusinessDay:
/// before the night cutoff = yesterday, so the night shift keeps its start date); a posted day that is not it → 403.
/// Draft = always allowed while the shift is open; «تقفيل الشيفت» = only when every SalesEntryChecks rule passes (server
/// side; the JS only mirrors it) → closed and locked for the cashier. The branch manager then approves the whole day or
/// returns a shift (SalesDailyController); a holder of UnlockSalesDay can unlock an approved day.
/// Save is all-or-nothing: the shift's lines are replaced and the shift updated in ONE SaveChanges.
/// Also: invoice-proof uploads (images / PDF, private storage), the Excel template and the Excel parse (pre-fills the form
/// only — nothing is saved by an upload).
/// </summary>
[Authorize]
public class SalesEntryController : Controller
{
    private const decimal MaxAmount = 100_000_000m;
    private const int MaxAttachments = 10;
    private const string AttachmentFolder = "sales";
    private static readonly string[] AttachmentExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".pdf" };

    private readonly IApplicationDbContext _context;
    private readonly IBranchAccessService _branchAccess;
    private readonly ISalesLookupService _lookup;
    private readonly ISalesMetricsService _metrics;
    private readonly IMoneySettingsService _money;
    private readonly ITaskAttachmentService _uploads;
    private readonly IFileStorageService _storage;
    private readonly ISalesExcelService _excel;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IAuthorizationService _authorization;
    private readonly BranchAudit.Application.Pos.Contracts.IPosBranchSwitch _posSwitch;

    public SalesEntryController(IApplicationDbContext context, IBranchAccessService branchAccess, ISalesLookupService lookup,
        ISalesMetricsService metrics, IMoneySettingsService money, ITaskAttachmentService uploads, IFileStorageService storage,
        ISalesExcelService excel, UserManager<ApplicationUser> users, IAuthorizationService authorization,
        BranchAudit.Application.Pos.Contracts.IPosBranchSwitch posSwitch)
    {
        _context = context;
        _branchAccess = branchAccess;
        _lookup = lookup;
        _metrics = metrics;
        _money = money;
        _uploads = uploads;
        _storage = storage;
        _excel = excel;
        _users = users;
        _authorization = authorization;
        _posSwitch = posSwitch;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ===================================================================== page

    [Authorize(Policy = Policies.EnterSales)]
    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, SalesShift? shift, CancellationToken ct)
    {
        var resolved = await ResolveBranchAsync(branchId);
        if (resolved is null)
        {
            if (branchId is not null)
                return Forbid();
            return View(new SalesEntryViewModel { HasBranch = false, BusinessDay = _lookup.BusinessDay() });
        }

        var day = await LoadDayAsync(resolved.Value, _lookup.BusinessDay(), ct);
        var vm = await BuildAsync(resolved.Value, day, shift, null, new List<string>(), ct);
        return View(vm);
    }

    [Authorize(Policy = Policies.EnterSales)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(SalesEntryInput input, string? businessDate, CancellationToken ct)
    {
        var businessDay = _lookup.BusinessDay();
        // اليوم التجاري الحالي بس — أي يوم تاني مقفول على السيرفر (مش بس الزرار مستخبي).
        if (businessDate is not null && businessDate != businessDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            return Forbid();
        if (!await _branchAccess.CanAccessBranchAsync(input.BranchId))
            return Forbid();
        if (input.Shift is not SalesShift shift || !Enum.IsDefined(shift))
            return BadRequest();

        var day = await LoadDayAsync(input.BranchId, businessDay, ct, tracking: true);
        if (day?.Status == SalesEntryStatus.Approved)
            return Forbid(); // اليوم المعتمد مقفول لحد ما مدير الجودة يفتحه
        var entry = day?.Shifts.FirstOrDefault(s => s.Shift == shift);
        // كاشير واحد بس لكل شيفت — وبعد التقفيل الشيفت مقفول عليه
        if (entry is not null && (entry.CashierUserId != UserId || entry.Status == SalesShiftStatus.Closed))
            return Forbid();
        // 2026-12-01 (POS): a POS shift's lines are derived from its orders — never typed; a POS branch opens new shifts on
        // «نقطة البيع» (a manual shift already started before the switch was turned on can still be finished here).
        if (entry?.Source == SalesEntrySource.Pos || (entry is null && await _posSwitch.UsesPosAsync(input.BranchId, ct)))
            return Forbid();
        if (input.Source == SalesEntrySource.Pos)
            input.Source = SalesEntrySource.Manual;

        var close = input.Intent == "close";
        var errors = ModelState.IsValid ? new List<string>() : new List<string> { UiText.T("فيه قيم مش أرقام صحيحة — راجع الخانات.") };
        var apps = await _lookup.AppsAsync(includeInactive: true, ct);
        var activeMethods = await _lookup.ActivePaymentMethodsAsync(ct);
        var usedAppIds = entry?.AppLines.Select(l => l.SalesAppId).ToHashSet() ?? new HashSet<int>();
        var usedMethods = entry?.PaymentLines.Select(l => l.Method).ToHashSet() ?? new HashSet<SalesPaymentMethod>();

        var lines = BuildLines(input, businessDay, apps, activeMethods, usedMethods, usedAppIds, errors);
        if (errors.Count == 0 && close && !SalesEntryChecks.AllPass(Checks(input.Gross ?? 0m, lines)))
            errors.Add(UiText.T("مينفعش تقفل الشيفت قبل ما الفحوصات كلها تبقى خضرا — احفظه مسودة لحد ما تظبطه."));

        if (errors.Count > 0)
            return View(nameof(Index), await BuildAsync(input.BranchId, day, shift, input, errors, ct));

        var now = DateTime.UtcNow;
        if (day is null)
        {
            day = new DailySalesEntry { BranchId = input.BranchId, BusinessDate = businessDay, CreatedAt = now, CreatedBy = UserId };
            _context.DailySalesEntries.Add(day);
        }
        if (entry is null)
        {
            entry = new SalesShiftEntry { Shift = shift, CashierUserId = UserId, CreatedAt = now, CreatedBy = UserId };
            day.Shifts.Add(entry);
        }
        else
        {
            // كل سطور الشيفت بتتبدل في نفس الحفظ (all-or-nothing)
            _context.DailySalesChannelLines.RemoveRange(entry.ChannelLines);
            _context.DailySalesAppLines.RemoveRange(entry.AppLines);
            _context.DailySalesPaymentLines.RemoveRange(entry.PaymentLines);
            entry.ChannelLines.Clear();
            entry.AppLines.Clear();
            entry.PaymentLines.Clear();
            entry.UpdatedAt = now;
            entry.UpdatedBy = UserId;
        }

        entry.Gross = input.Gross ?? 0m;
        entry.Tax = input.Tax ?? 0m;
        entry.Orders = input.Orders ?? 0;
        entry.Discounts = input.Discounts ?? 0m;
        entry.VoidCount = input.VoidCount ?? 0;
        entry.VoidAmount = input.VoidAmount ?? 0m;
        entry.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        entry.Source = Enum.IsDefined(input.Source) ? input.Source : SalesEntrySource.Manual;
        foreach (var l in lines.Channels) entry.ChannelLines.Add(l);
        foreach (var l in lines.Apps) entry.AppLines.Add(l);
        foreach (var l in lines.Payments) entry.PaymentLines.Add(l);
        if (close)
        {
            entry.Status = SalesShiftStatus.Closed;
            entry.ClosedAt = now;
        }

        try
        {
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            // the unique (branch, day) / (day, shift) indexes — another cashier took this shift a moment ago
            return View(nameof(Index), await BuildAsync(input.BranchId, await LoadDayAsync(input.BranchId, businessDay, ct), shift, input,
                new List<string> { UiText.T("الشيفت ده اتسجل من شوية من حساب تاني — حدّث الصفحة.") }, ct));
        }

        TempData["ToastSuccess"] = close
            ? UiText.T("تم تقفيل الشيفت {0} — مدير الفرع هيراجع ويعتمد اليوم.", SalesText.Shift(shift))
            : UiText.T("تم حفظ المسودة.");
        return RedirectToAction(nameof(Index), new { branchId = input.BranchId, shift });
    }

    // ===================================================================== unlock (QM)

    [Authorize(Policy = Policies.UnlockSalesDay)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(int id, string? returnUrl, CancellationToken ct)
    {
        var day = await _context.DailySalesEntries.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (day is null)
            return NotFound();
        // الفتح للتعديل بيفيد اليوم التجاري الحالي بس (الأيام اللي فاتت مقفولة للتعديل على أي حال).
        if (!await _branchAccess.CanAccessBranchAsync(day.BranchId) || day.BusinessDate != _lookup.BusinessDay())
            return Forbid();
        if (day.Status != SalesEntryStatus.Approved)
        {
            TempData["ToastError"] = UiText.T("اليوم ده مش معتمد أصلًا.");
        }
        else
        {
            day.Status = SalesEntryStatus.Draft;
            day.UnlockedAt = DateTime.UtcNow;
            day.UnlockedBy = UserId;
            day.UpdatedAt = day.UnlockedAt;
            day.UpdatedBy = UserId;
            await _context.SaveChangesAsync(CancellationToken.None);
            TempData["ToastSuccess"] = UiText.T("تم فتح اليوم — مدير الفرع يقدر يرجّع شيفت للكاشير ويعتمد تاني.");
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return RedirectToAction("Index", "SalesDaily", new { branch = day.BranchId, date = day.BusinessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
    }

    // ===================================================================== attachments

    [Authorize(Policy = Policies.EnterSales)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxAttachments * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> UploadAttachments(int branchId, SalesShift shift, List<IFormFile> files, CancellationToken ct)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId) || !Enum.IsDefined(shift))
            return Forbid();
        var businessDay = _lookup.BusinessDay();
        var day = await LoadDayAsync(branchId, businessDay, ct, tracking: true);
        var entry = day?.Shifts.FirstOrDefault(s => s.Shift == shift);
        if (day?.Status == SalesEntryStatus.Approved
            || (entry is not null && (entry.CashierUserId != UserId || entry.Status == SalesShiftStatus.Closed)))
            return Forbid();
        // 2026-12-01 (POS): no manual draft on a POS shift / a new shift of a POS branch (same rule as Save)
        if (entry?.Source == SalesEntrySource.Pos || (entry is null && await _posSwitch.UsesPosAsync(branchId, ct)))
            return Forbid();

        var current = entry?.Attachments.Count(a => a.IsActive) ?? 0;
        if (current + files.Count > MaxAttachments)
            return BadRequest(new { error = UiText.T("أقصى عدد {0} ملفات للشيفت.", MaxAttachments) });
        var invalid = await _uploads.ValidateAsync(files, AttachmentExtensions, UiText.T("صور أو PDF بس"));
        if (invalid is not null)
            return BadRequest(new { error = invalid });

        // أول مرفق قبل أي حفظ: بنعمل مسودة فاضية للشيفت (المسودة مسموحة دايمًا) — والشيفت بيبقى باسم الكاشير ده.
        var now = DateTime.UtcNow;
        if (day is null)
        {
            day = new DailySalesEntry { BranchId = branchId, BusinessDate = businessDay, CreatedAt = now, CreatedBy = UserId };
            _context.DailySalesEntries.Add(day);
        }
        if (entry is null)
        {
            entry = new SalesShiftEntry { Shift = shift, CashierUserId = UserId, CreatedAt = now, CreatedBy = UserId };
            day.Shifts.Add(entry);
        }
        foreach (var f in await _uploads.StoreFilesAsync(files, AttachmentFolder, ct))
            entry.Attachments.Add(new SalesAttachment
            {
                FilePath = f.Key, FileName = f.FileName, ContentType = f.ContentType, SizeBytes = f.SizeBytes,
                UploadedByUserId = UserId, CreatedAt = now, CreatedBy = UserId
            });
        try
        {
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = UiText.T("الشيفت ده اتسجل من شوية من حساب تاني — حدّث الصفحة.") });
        }
        return PartialView("_Attachments", AttachmentViews(entry.Attachments, locked: false));
    }

    [Authorize(Policy = Policies.EnterSales)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAttachment(int id, CancellationToken ct)
    {
        var file = await _context.SalesAttachments.Include(a => a.ShiftEntry).ThenInclude(s => s.Day)
            .FirstOrDefaultAsync(a => a.Id == id && a.IsActive, ct);
        if (file is null)
            return NotFound();
        var shift = file.ShiftEntry;
        if (!await _branchAccess.CanAccessBranchAsync(shift.Day.BranchId) || shift.CashierUserId != UserId
            || shift.Status == SalesShiftStatus.Closed || shift.Day.Status == SalesEntryStatus.Approved
            || shift.Day.BusinessDate != _lookup.BusinessDay())
            return Forbid();

        file.IsActive = false;
        file.UpdatedAt = DateTime.UtcNow;
        file.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        var rest = await _context.SalesAttachments.AsNoTracking().Where(a => a.SalesShiftEntryId == file.SalesShiftEntryId).ToListAsync(ct);
        return PartialView("_Attachments", AttachmentViews(rest, locked: false));
    }

    /// <summary>Serves a proof file: ViewSales on that branch, or the cashier of that shift.</summary>
    [HttpGet]
    public async Task<IActionResult> Attachment(int id, CancellationToken ct)
    {
        var file = await _context.SalesAttachments.AsNoTracking().Include(a => a.ShiftEntry).ThenInclude(s => s.Day)
            .FirstOrDefaultAsync(a => a.Id == id && a.IsActive, ct);
        if (file is null || !await _branchAccess.CanAccessBranchAsync(file.ShiftEntry.Day.BranchId))
            return NotFound();
        var mine = file.ShiftEntry.CashierUserId == UserId;
        if (!mine && !(await _authorization.AuthorizeAsync(User, Policies.ViewSales)).Succeeded)
            return NotFound();
        var path = _storage.GetPrivateFilePath(file.FilePath);
        if (path is null)
            return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return file.IsImage ? PhysicalFile(path, file.ContentType) : PhysicalFile(path, file.ContentType, file.FileName);
    }

    // ===================================================================== Excel

    [Authorize(Policy = Policies.EnterSales)]
    [HttpGet]
    public async Task<IActionResult> Template(int branchId, SalesShift shift, CancellationToken ct)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId))
            return Forbid();
        var branch = await _context.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => b.Name).FirstOrDefaultAsync(ct);
        if (branch is null)
            return NotFound();
        var day = _lookup.BusinessDay();
        var bytes = _excel.BuildTemplate(branch, day, SalesText.ShiftAr(shift), await _lookup.AppsAsync(false, ct), await _lookup.ActivePaymentMethodsAsync(ct));
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"نموذج مبيعات {branch} {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {SalesText.ShiftAr(shift)}.xlsx");
    }

    /// <summary>Parses an uploaded template and returns the values to PRE-FILL the form (+ row errors). Saves nothing.</summary>
    [Authorize(Policy = Policies.EnterSales)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(SalesExcelService.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> ParseExcel(int branchId, IFormFile? file, CancellationToken ct)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId))
            return Forbid();
        if (file is null || file.Length == 0)
            return BadRequest(new { error = UiText.T("اختار ملف Excel الأول.") });
        if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = UiText.T("الملف لازم يكون Excel بامتداد .xlsx (نزّل النموذج واملاه).") });
        if (file.Length > SalesExcelService.MaxBytes)
            return BadRequest(new { error = UiText.T("الملف أكبر من 2 م.ب.") });

        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        stream.Position = 0;
        var head = new byte[4];
        if (await stream.ReadAsync(head, ct) < 4 || head[0] != 'P' || head[1] != 'K' || head[2] != 3 || head[3] != 4)
            return BadRequest(new { error = UiText.T("الملف مش ملف Excel سليم (.xlsx) — نزّل النموذج واملاه.") });
        stream.Position = 0;

        var result = _excel.Parse(stream, await _lookup.AppsAsync(false, ct), await _lookup.ActivePaymentMethodsAsync(ct));
        var v = result.Values;
        return Json(new
        {
            errors = result.Errors,
            values = new
            {
                gross = v.Gross, tax = v.Tax, orders = v.Orders, discounts = v.Discounts, voidCount = v.VoidCount, voidAmount = v.VoidAmount,
                channels = v.Channels.ToDictionary(c => c.Key!, c => new { amount = c.Amount, orders = c.Orders }),
                apps = v.Apps.GroupBy(a => a.SalesAppId).ToDictionary(g => g.Key.ToString(CultureInfo.InvariantCulture),
                    g => new { amount = g.Last().Amount, orders = g.Last().Orders }),
                payments = v.Payments.ToDictionary(p => p.Key!, p => new { amount = p.Amount, orders = p.Orders })
            }
        });
    }

    // ===================================================================== helpers

    private sealed record Lines(List<DailySalesChannelLine> Channels, List<DailySalesAppLine> Apps, List<DailySalesPaymentLine> Payments);

    /// <summary>
    /// Validates the posted rows and builds the shift lines. «تطبيقات التوصيل» و«عبر التطبيق» = مجموع سطور التطبيقات
    /// (السيرفر بيحسبهم ومش بيقرا القيمة المبعوتة)، والعمولة = SalesCommission بالنسبة السارية في اليوم التجاري (snapshot).
    /// </summary>
    private static Lines BuildLines(SalesEntryInput input, DateOnly day, List<SalesApp> apps, HashSet<SalesPaymentMethod> activeMethods,
        HashSet<SalesPaymentMethod> usedMethods, HashSet<int> usedAppIds, List<string> errors)
    {
        void Amount(decimal? v, string what)
        {
            if (v is < 0 or > MaxAmount)
                errors.Add(UiText.T("«{0}»: القيمة لازم تكون بين 0 و {1}.", what, MaxAmount.ToString("#,0", CultureInfo.InvariantCulture)));
            else if (v is decimal d && decimal.Round(d, 2) != d)
                errors.Add(UiText.T("«{0}»: بحد أقصى رقمين عشريين.", what));
        }
        void Count(int? v, string what)
        {
            if (v is < 0 or > 1_000_000)
                errors.Add(UiText.T("«{0}»: العدد لازم يكون بين 0 و 1,000,000.", what));
        }

        Amount(input.Gross, UiText.T("إجمالي المبيعات"));
        Amount(input.Tax, UiText.T("الضريبة"));
        Amount(input.Discounts, UiText.T("الخصومات"));
        Amount(input.VoidAmount, UiText.T("طلبات ملغية — القيمة"));
        Count(input.Orders, UiText.T("عدد الطلبات"));
        Count(input.VoidCount, UiText.T("طلبات ملغية — العدد"));
        if ((input.Tax ?? 0) > (input.Gross ?? 0))
            errors.Add(UiText.T("الضريبة مينفعش تكون أكبر من إجمالي المبيعات."));
        if (input.Notes is { Length: > 1000 })
            errors.Add(UiText.T("الملاحظات أطول من 1000 حرف."));

        // apps (+ commission snapshot)
        var appLines = new List<DailySalesAppLine>();
        foreach (var row in input.Apps.Where(a => (a.Amount ?? 0) != 0 || (a.Orders ?? 0) != 0))
        {
            var app = apps.FirstOrDefault(a => a.Id == row.SalesAppId);
            if (app is null || (!app.IsActive && !usedAppIds.Contains(app.Id)))
            {
                errors.Add(UiText.T("تطبيق توصيل مش متاح."));
                continue;
            }
            var name = SalesText.AppName(app);
            Amount(row.Amount, name);
            Count(row.Orders, name);
            if (appLines.Any(l => l.SalesAppId == app.Id))
            {
                errors.Add(UiText.T("«{0}» متكرر.", name));
                continue;
            }
            var rate = SalesLookupService.RateOn(app, day);
            if (rate is null)
            {
                errors.Add(UiText.T("«{0}» مالوش نسبة عمولة سارية النهارده — راجع «إعدادات المبيعات».", name));
                continue;
            }
            var amount = row.Amount ?? 0m;
            appLines.Add(new DailySalesAppLine
            {
                SalesAppId = app.Id, Amount = amount, Orders = row.Orders ?? 0,
                CommissionRate = rate.Value, CommissionAmount = SalesCommission.Commission(amount, rate.Value)
            });
        }
        var appsAmount = appLines.Sum(l => l.Amount);
        var appsOrders = appLines.Sum(l => l.Orders);

        // channels (DeliveryApps computed)
        var channelLines = new List<DailySalesChannelLine>();
        foreach (var c in SalesText.TypedChannels)
        {
            var row = input.Channels.FirstOrDefault(x => x.Key == c.ToString());
            Amount(row?.Amount, SalesText.Channel(c));
            Count(row?.Orders, SalesText.Channel(c));
            if ((row?.Amount ?? 0) != 0 || (row?.Orders ?? 0) != 0)
                channelLines.Add(new DailySalesChannelLine { Channel = c, Amount = row!.Amount ?? 0m, Orders = row.Orders ?? 0 });
        }
        if (appsAmount != 0 || appsOrders != 0)
            channelLines.Add(new DailySalesChannelLine { Channel = SalesChannel.DeliveryApps, Amount = appsAmount, Orders = appsOrders });

        // payment methods (ViaApp computed; a switched-off method is refused unless it is already on the shift)
        var paymentLines = new List<DailySalesPaymentLine>();
        foreach (var m in SalesText.PaymentMethods.Where(m => m != SalesPaymentMethod.ViaApp))
        {
            var row = input.Payments.FirstOrDefault(x => x.Key == m.ToString());
            if ((row?.Amount ?? 0) == 0 && (row?.Orders ?? 0) == 0)
                continue;
            if (!activeMethods.Contains(m) && !usedMethods.Contains(m))
            {
                errors.Add(UiText.T("طريقة الدفع «{0}» موقوفة.", SalesText.Payment(m)));
                continue;
            }
            Amount(row!.Amount, SalesText.Payment(m));
            Count(row.Orders, SalesText.Payment(m));
            paymentLines.Add(new DailySalesPaymentLine { Method = m, Amount = row.Amount ?? 0m, Orders = row.Orders ?? 0 });
        }
        if (appsAmount != 0 || appsOrders != 0)
            paymentLines.Add(new DailySalesPaymentLine { Method = SalesPaymentMethod.ViaApp, Amount = appsAmount, Orders = appsOrders });

        return new Lines(channelLines, appLines, paymentLines);
    }

    private static IReadOnlyList<SalesEntryChecks.Result> Checks(decimal gross, Lines lines) =>
        SalesEntryChecks.Run(gross,
            lines.Channels.Sum(l => l.Amount),
            lines.Payments.Sum(l => l.Amount),
            lines.Apps.Sum(l => l.Amount),
            lines.Channels.Where(l => l.Channel == SalesChannel.DeliveryApps).Sum(l => l.Amount));

    private async Task<int?> ResolveBranchAsync(int? branchId)
    {
        if (branchId is int requested)
            return await _branchAccess.CanAccessBranchAsync(requested) ? requested : null;
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();
        if (scope is { Count: > 0 })
            return await _context.Branches.Where(b => scope.Contains(b.Id) && b.IsActive).OrderBy(b => b.Name).Select(b => (int?)b.Id).FirstOrDefaultAsync();
        return null;
    }

    private Task<DailySalesEntry?> LoadDayAsync(int branchId, DateOnly businessDay, CancellationToken ct, bool tracking = false)
    {
        var q = _context.DailySalesEntries
            .Include(e => e.Shifts).ThenInclude(s => s.ChannelLines)
            .Include(e => e.Shifts).ThenInclude(s => s.AppLines)
            .Include(e => e.Shifts).ThenInclude(s => s.PaymentLines)
            .Include(e => e.Shifts).ThenInclude(s => s.Attachments)
            .AsSplitQuery()
            .Where(e => e.BranchId == branchId && e.BusinessDate == businessDay);
        return (tracking ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
    }

    private static SalesEntryInput ToInput(SalesShiftEntry e) => new()
    {
        Shift = e.Shift,
        Gross = e.Gross,
        Tax = e.Tax,
        Orders = e.Orders,
        Discounts = e.Discounts,
        VoidCount = e.VoidCount,
        VoidAmount = e.VoidAmount,
        Notes = e.Notes,
        Source = e.Source,
        Channels = e.ChannelLines.Select(l => new SalesAmountInput { Key = l.Channel.ToString(), Amount = l.Amount, Orders = l.Orders }).ToList(),
        Apps = e.AppLines.Select(l => new SalesAppInput { SalesAppId = l.SalesAppId, Amount = l.Amount, Orders = l.Orders }).ToList(),
        Payments = e.PaymentLines.Select(l => new SalesAmountInput { Key = l.Method.ToString(), Amount = l.Amount, Orders = l.Orders }).ToList()
    };

    /// <summary>
    /// The shift shown: the requested one when it is free or mine; else my open shift; else the first free shift; else my
    /// closed shift (read-only); else none (every shift taken by others).
    /// </summary>
    private SalesShift? PickShift(DailySalesEntry? day, SalesShift? requested)
    {
        var shifts = day?.Shifts ?? new List<SalesShiftEntry>();
        bool Free(SalesShift s) => shifts.All(x => x.Shift != s);
        bool Mine(SalesShift s) => shifts.Any(x => x.Shift == s && x.CashierUserId == UserId);
        if (requested is SalesShift r && Enum.IsDefined(r) && (Free(r) || Mine(r)))
            return r;
        var openMine = shifts.FirstOrDefault(x => x.CashierUserId == UserId && x.Status == SalesShiftStatus.Open);
        if (openMine is not null)
            return openMine.Shift;
        foreach (var s in SalesText.Shifts)
            if (Free(s))
                return s;
        return shifts.FirstOrDefault(x => x.CashierUserId == UserId)?.Shift;
    }

    private async Task<SalesEntryViewModel> BuildAsync(int branchId, DailySalesEntry? day, SalesShift? requested, SalesEntryInput? input,
        List<string> errors, CancellationToken ct)
    {
        var businessDay = _lookup.BusinessDay();
        var branch = await _context.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => new { b.Name, b.NameEn, b.Code }).FirstAsync(ct);
        var shift = input?.Shift ?? PickShift(day, requested);
        var entry = day?.Shifts.FirstOrDefault(s => s.Shift == shift);
        if (entry is not null && entry.CashierUserId != UserId)
        {
            entry = null; // someone else's shift is never shown in the form
            shift = null;
        }
        var apps = await _lookup.AppsAsync(includeInactive: true, ct);
        var used = entry?.AppLines.Select(l => l.SalesAppId).ToHashSet() ?? new HashSet<int>();
        var methods = await _lookup.ActivePaymentMethodsAsync(ct);
        foreach (var m in entry?.PaymentLines.Select(l => l.Method) ?? Enumerable.Empty<SalesPaymentMethod>())
            methods.Add(m);
        var names = await _metrics.UserNamesAsync((day?.Shifts.Select(s => s.CashierUserId) ?? Enumerable.Empty<string>())
            .Append(UserId).Append(entry?.ReturnedBy ?? string.Empty), ct);

        input ??= entry is null ? new SalesEntryInput() : ToInput(entry);
        input.BranchId = branchId;
        input.Shift = shift;

        var vm = new SalesEntryViewModel
        {
            BranchId = branchId,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            BranchCode = branch.Code,
            Branches = (await _metrics.BranchesAsync(ct)),
            BusinessDay = businessDay,
            CashierName = names.GetValueOrDefault(UserId, string.Empty),
            ShiftChips = SalesText.Shifts.Select(s =>
            {
                var x = day?.Shifts.FirstOrDefault(e => e.Shift == s);
                return new SalesShiftChip(s, x?.Status, x is null ? null : names.GetValueOrDefault(x.CashierUserId), x?.CashierUserId == UserId);
            }).ToList(),
            Shift = shift,
            ShiftEntryId = entry?.Id,
            ShiftStatus = entry?.Status ?? SalesShiftStatus.Open,
            DayApproved = day?.Status == SalesEntryStatus.Approved,
            ClosedAt = entry?.ClosedAt,
            ReturnNote = entry?.Status == SalesShiftStatus.Open ? entry.ReturnNote : null,
            ReturnedByName = entry?.ReturnedBy is { } rb ? names.GetValueOrDefault(rb) : null,
            Input = input,
            Apps = apps.Where(a => a.IsActive || used.Contains(a.Id)).Select(a => new SalesEntryAppOption
            {
                Id = a.Id, Name = SalesText.AppName(a), Color = a.Color, Rate = SalesLookupService.RateOn(a, businessDay)
            }).ToList(),
            PaymentMethods = SalesText.PaymentMethods.Where(methods.Contains).ToList(),
            Attachments = AttachmentViews(entry?.Attachments ?? new List<SalesAttachment>(),
                entry?.Status == SalesShiftStatus.Closed || day?.Status == SalesEntryStatus.Approved),
            Money = await _money.GetAsync(ct),
            ErrorMessages = errors,
            UsesPos = await _posSwitch.UsesPosAsync(branchId, ct),
            // 2026-12-01: a POS shift (or a new shift of a POS branch) is shown read-only — its lines come from the POS
            PosLocked = entry?.Source == SalesEntrySource.Pos || (entry is null && await _posSwitch.UsesPosAsync(branchId, ct))
        };
        vm.Branches = vm.Branches.Count > 1 ? vm.Branches : new List<SalesBranchOption>();

        // the checks of what is shown (same rule as the save; apps → channel / ViaApp computed)
        var appsTotal = input.Apps.Sum(a => a.Amount ?? 0m);
        var typedChannels = input.Channels.Where(c => c.Key != nameof(SalesChannel.DeliveryApps)).Sum(c => c.Amount ?? 0m);
        var typedPayments = input.Payments.Where(p => p.Key != nameof(SalesPaymentMethod.ViaApp)).Sum(p => p.Amount ?? 0m);
        vm.Checks = SalesEntryChecks.Run(input.Gross ?? 0m, typedChannels + appsTotal, typedPayments + appsTotal, appsTotal, appsTotal);
        return vm;
    }

    private List<SalesAttachmentView> AttachmentViews(IEnumerable<SalesAttachment> files, bool locked) =>
        files.Where(a => a.IsActive).OrderBy(a => a.Id).Select(a => new SalesAttachmentView
        {
            Id = a.Id,
            FileName = a.FileName,
            IsImage = a.IsImage,
            Size = ITaskAttachmentService.SizeText(a.SizeBytes),
            UploadedAt = BranchAudit.Domain.Common.AppClock.ToBusinessTime(a.CreatedAt).ToString("HH:mm", CultureInfo.InvariantCulture),
            Url = Url.Action(nameof(Attachment), new { id = a.Id }) ?? string.Empty,
            CanDelete = !locked
        }).ToList();
}
