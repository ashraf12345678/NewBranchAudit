using System.Globalization;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using ClosedXML.Excel;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-21: Sales — the day's Excel template («تحميل النموذج») and its parser («رفع ملف Excel»), ClosedXML (MIT).
/// The workbook mirrors the SHIFT form (2026-10-24), one sheet per section: «الملخص» (label | value), «القنوات»,
/// «التطبيقات» and «طرق الدفع» (name | amount | orders). The cashier and shift come from the logged-in user + the chosen
/// shift, not from the file.
/// Sheet names, headers and row labels are always Arabic (they are what the parser matches), whatever the UI language.
/// Parsing NEVER saves anything: it returns the values to pre-fill the form plus row-level Arabic errors; the branch
/// reviews and saves / closes the shift as usual. «تطبيقات التوصيل» and «عبر التطبيق» are not in the template — they
/// are the sum of the app rows, exactly like the form.
/// </summary>
public interface ISalesExcelService
{
    byte[] BuildTemplate(string branchName, DateOnly day, string shiftLabel, IReadOnlyList<SalesApp> apps, IReadOnlyCollection<SalesPaymentMethod> methods);

    SalesExcelParseResult Parse(Stream file, IReadOnlyList<SalesApp> apps, IReadOnlyCollection<SalesPaymentMethod> methods);
}

public sealed class SalesExcelParseResult
{
    public SalesEntryInput Values { get; } = new();
    public List<string> Errors { get; } = new();
}

public class SalesExcelService : ISalesExcelService
{
    public const long MaxBytes = 2 * 1024 * 1024;

    private const string SummarySheet = "الملخص";
    private const string ChannelsSheet = "القنوات";
    private const string AppsSheet = "التطبيقات";
    private const string PaymentsSheet = "طرق الدفع";

    private const string HAmount = "المبلغ";
    private const string HOrders = "عدد الطلبات";

    private static readonly (string Label, string Field)[] SummaryRows =
    {
        ("إجمالي المبيعات (شامل الضريبة)", nameof(SalesEntryInput.Gross)),
        ("الضريبة", nameof(SalesEntryInput.Tax)),
        ("عدد الطلبات", nameof(SalesEntryInput.Orders)),
        ("الخصومات", nameof(SalesEntryInput.Discounts)),
        ("طلبات ملغية — العدد", nameof(SalesEntryInput.VoidCount)),
        ("طلبات ملغية — القيمة", nameof(SalesEntryInput.VoidAmount))
    };

    // ============================================================ template

    public byte[] BuildTemplate(string branchName, DateOnly day, string shiftLabel, IReadOnlyList<SalesApp> apps, IReadOnlyCollection<SalesPaymentMethod> methods)
    {
        using var wb = new XLWorkbook();
        wb.RightToLeft = true;

        var summary = wb.AddWorksheet(SummarySheet);
        Header(summary, "البند", "القيمة");
        for (var i = 0; i < SummaryRows.Length; i++)
        {
            summary.Cell(i + 2, 1).Value = SummaryRows[i].Label;
            NumberCell(summary.Cell(i + 2, 2), integer: SummaryRows[i].Field is nameof(SalesEntryInput.Orders) or nameof(SalesEntryInput.VoidCount));
        }
        summary.Cell(SummaryRows.Length + 3, 1).Value = $"{branchName} — {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} — {shiftLabel}";
        summary.Cell(SummaryRows.Length + 3, 1).Style.Font.FontColor = XLColor.Gray;

        var channels = wb.AddWorksheet(ChannelsSheet);
        Header(channels, "القناة", HAmount, HOrders);
        var row = 2;
        foreach (var c in SalesText.TypedChannels)
        {
            channels.Cell(row, 1).Value = SalesText.ChannelAr(c);
            NumberCell(channels.Cell(row, 2), false);
            NumberCell(channels.Cell(row, 3), true);
            row++;
        }
        channels.Cell(row + 1, 1).Value = "«تطبيقات التوصيل» = مجموع شيت «التطبيقات» (بيتحسب تلقائيًا)";
        channels.Cell(row + 1, 1).Style.Font.FontColor = XLColor.Gray;

        var appsSheet = wb.AddWorksheet(AppsSheet);
        Header(appsSheet, "التطبيق", HAmount, HOrders);
        row = 2;
        foreach (var a in apps)
        {
            appsSheet.Cell(row, 1).Value = a.NameAr;
            NumberCell(appsSheet.Cell(row, 2), false);
            NumberCell(appsSheet.Cell(row, 3), true);
            row++;
        }

        var payments = wb.AddWorksheet(PaymentsSheet);
        Header(payments, "الطريقة", HAmount, HOrders);
        row = 2;
        foreach (var m in SalesText.PaymentMethods.Where(m => m != SalesPaymentMethod.ViaApp && methods.Contains(m)))
        {
            payments.Cell(row, 1).Value = SalesText.PaymentAr(m);
            NumberCell(payments.Cell(row, 2), false);
            NumberCell(payments.Cell(row, 3), true);
            row++;
        }
        payments.Cell(row + 1, 1).Value = "«عبر التطبيق» = مجموع شيت «التطبيقات» (بيتحسب تلقائيًا)";
        payments.Cell(row + 1, 1).Style.Font.FontColor = XLColor.Gray;

        foreach (var ws in new[] { summary, channels, appsSheet, payments })
        {
            ws.RightToLeft = true;
            ws.Column(1).Width = 34;           // labels / names (the grey note rows may overflow — fine)
            ws.Columns(2, 7).Width = 16;       // amounts / counts
        }
        summary.SetTabActive();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Header(IXLWorksheet ws, params string[] titles)
    {
        for (var i = 0; i < titles.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = titles[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromArgb(0xE9, 0xF0, 0xF2);
        }
        ws.SheetView.FreezeRows(1);
    }

    private static void NumberCell(IXLCell cell, bool integer)
    {
        cell.Style.NumberFormat.Format = integer ? "0" : "#,##0.00";
        cell.Style.Fill.BackgroundColor = XLColor.FromArgb(0xFF, 0xFC, 0xF6);
    }

    // ============================================================ parse

    public SalesExcelParseResult Parse(Stream file, IReadOnlyList<SalesApp> apps, IReadOnlyCollection<SalesPaymentMethod> methods)
    {
        var result = new SalesExcelParseResult();
        XLWorkbook wb;
        try
        {
            wb = new XLWorkbook(file);
        }
        catch (Exception)
        {
            result.Errors.Add(UiText.T("الملف مش ملف Excel سليم (.xlsx) — نزّل النموذج واملاه."));
            return result;
        }

        using (wb)
        {
            var v = result.Values;
            v.Source = SalesEntrySource.Excel;

            if (Sheet(wb, SummarySheet, result) is { } summary)
            {
                foreach (var row in DataRows(summary))
                {
                    var label = Text(row.Cell(1));
                    if (label.Length == 0)
                        continue;
                    var def = SummaryRows.FirstOrDefault(s => Same(s.Label, label));
                    if (def.Label is null)
                        continue; // notes / the branch line
                    var cell = row.Cell(2);
                    switch (def.Field)
                    {
                        case nameof(SalesEntryInput.Gross): v.Gross = Dec(cell, SummarySheet, def.Label, result); break;
                        case nameof(SalesEntryInput.Tax): v.Tax = Dec(cell, SummarySheet, def.Label, result); break;
                        case nameof(SalesEntryInput.Orders): v.Orders = Int(cell, SummarySheet, def.Label, result); break;
                        case nameof(SalesEntryInput.Discounts): v.Discounts = Dec(cell, SummarySheet, def.Label, result); break;
                        case nameof(SalesEntryInput.VoidCount): v.VoidCount = Int(cell, SummarySheet, def.Label, result); break;
                        case nameof(SalesEntryInput.VoidAmount): v.VoidAmount = Dec(cell, SummarySheet, def.Label, result); break;
                    }
                }
            }

            if (Sheet(wb, ChannelsSheet, result, "القناة", HAmount, HOrders) is { } channels)
            {
                foreach (var row in DataRows(channels))
                {
                    var name = Text(row.Cell(1));
                    if (name.Length == 0 || name.StartsWith('«'))
                        continue;
                    var channel = SalesText.TypedChannels.Cast<SalesChannel?>().FirstOrDefault(c => Same(SalesText.ChannelAr(c!.Value), name));
                    if (channel is null)
                    {
                        result.Errors.Add(RowError(ChannelsSheet, row, UiText.T("القناة «{0}» مش معروفة.", name)));
                        continue;
                    }
                    v.Channels.Add(new SalesAmountInput
                    {
                        Key = channel.Value.ToString(),
                        Amount = Dec(row.Cell(2), ChannelsSheet, name, result, row),
                        Orders = Int(row.Cell(3), ChannelsSheet, name, result, row)
                    });
                }
            }

            if (Sheet(wb, AppsSheet, result, "التطبيق", HAmount, HOrders) is { } appsSheet)
            {
                foreach (var row in DataRows(appsSheet))
                {
                    var name = Text(row.Cell(1));
                    if (name.Length == 0)
                        continue;
                    var app = apps.FirstOrDefault(a => Same(a.NameAr, name) || (a.NameEn is not null && Same(a.NameEn, name)));
                    if (app is null)
                    {
                        result.Errors.Add(RowError(AppsSheet, row, UiText.T("التطبيق «{0}» مش موجود في «إعدادات المبيعات» أو موقوف.", name)));
                        continue;
                    }
                    v.Apps.Add(new SalesAppInput
                    {
                        SalesAppId = app.Id,
                        Amount = Dec(row.Cell(2), AppsSheet, name, result, row),
                        Orders = Int(row.Cell(3), AppsSheet, name, result, row)
                    });
                }
            }

            if (Sheet(wb, PaymentsSheet, result, "الطريقة", HAmount, HOrders) is { } payments)
            {
                foreach (var row in DataRows(payments))
                {
                    var name = Text(row.Cell(1));
                    if (name.Length == 0 || name.StartsWith('«'))
                        continue;
                    var method = SalesText.PaymentMethods.Cast<SalesPaymentMethod?>().FirstOrDefault(m => Same(SalesText.PaymentAr(m!.Value), name));
                    if (method is null or SalesPaymentMethod.ViaApp || !methods.Contains(method.Value))
                    {
                        result.Errors.Add(RowError(PaymentsSheet, row, UiText.T("طريقة الدفع «{0}» مش معروفة أو موقوفة.", name)));
                        continue;
                    }
                    v.Payments.Add(new SalesAmountInput
                    {
                        Key = method.Value.ToString(),
                        Amount = Dec(row.Cell(2), PaymentsSheet, name, result, row),
                        Orders = Int(row.Cell(3), PaymentsSheet, name, result, row)
                    });
                }
            }
        }
        return result;
    }

    private static IXLWorksheet? Sheet(XLWorkbook wb, string name, SalesExcelParseResult result, params string[] headers)
    {
        if (!wb.TryGetWorksheet(name, out var ws))
        {
            result.Errors.Add(UiText.T("الشيت «{0}» مش موجود في الملف — استخدم النموذج.", name));
            return null;
        }
        for (var i = 0; i < headers.Length; i++)
        {
            if (!Same(Text(ws.Cell(1, i + 1)), headers[i]))
            {
                result.Errors.Add(UiText.T("الشيت «{0}»: العمود {1} لازم يكون «{2}» — استخدم النموذج من غير ما تغيّر العناوين.", name, i + 1, headers[i]));
                return null;
            }
        }
        return ws;
    }

    private static IEnumerable<IXLRow> DataRows(IXLWorksheet ws)
    {
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
            yield return ws.Row(r);
    }

    private static string RowError(string sheet, IXLRow row, string message) =>
        UiText.T("شيت «{0}» — صف {1}: {2}", sheet, row.RowNumber(), message);

    private static string Text(IXLCell cell) => cell.GetFormattedString().Trim();

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static decimal? Dec(IXLCell cell, string sheet, string label, SalesExcelParseResult result, IXLRow? row = null)
    {
        var parsed = Number(cell);
        if (parsed is null)
            return null;
        var (ok, value) = parsed.Value;
        if (!ok || value < 0)
        {
            result.Errors.Add(Error(sheet, label, cell, row, UiText.T("لازم يكون رقم موجب")));
            return null;
        }
        return Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    private static int? Int(IXLCell cell, string sheet, string label, SalesExcelParseResult result, IXLRow? row = null)
    {
        var parsed = Number(cell);
        if (parsed is null)
            return null;
        var (ok, value) = parsed.Value;
        if (!ok || value < 0 || value != decimal.Truncate(value) || value > int.MaxValue)
        {
            result.Errors.Add(Error(sheet, label, cell, row, UiText.T("لازم يكون عدد صحيح موجب")));
            return null;
        }
        return (int)value;
    }

    private static string Error(string sheet, string label, IXLCell cell, IXLRow? row, string what) =>
        row is null
            ? UiText.T("شيت «{0}» — «{1}»: القيمة «{2}» {3}.", sheet, label, Text(cell), what)
            : RowError(sheet, row, UiText.T("«{0}»: القيمة «{1}» {2}.", label, Text(cell), what));

    /// <summary>null = empty cell; (false, _) = not a number.</summary>
    private static (bool Ok, decimal Value)? Number(IXLCell cell)
    {
        if (cell.IsEmpty())
            return null;
        if (cell.DataType == XLDataType.Number)
            return (true, (decimal)cell.GetDouble());
        var text = Text(cell);
        if (text.Length == 0)
            return null;
        var normalized = new string(text.Select(ch => ch is >= '٠' and <= '٩' ? (char)('0' + (ch - '٠')) : ch == '٫' ? '.' : ch).ToArray())
            .Replace(",", "").Replace("٬", "").Replace(" ", "");
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? (true, d) : (false, 0m);
    }
}
