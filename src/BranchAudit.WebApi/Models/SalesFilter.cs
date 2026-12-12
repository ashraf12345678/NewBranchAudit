using System.Globalization;
using System.Text;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-10-21: THE filter of «المبيعات اليومية» and «ملخص المبيعات» — bound from the query string by Index / Results
/// (and Export), so a refresh / bookmark / shared link opens the same view. Applied only by Services/SalesMetricsService
/// (never filter sales rows anywhere else). Same pattern as Models/TicketsFilter.
///
/// Filter rule («narrow what has data», 2026-10-21; 2026-10-24 shift grain): every number is recorded per SHIFT (one
/// cashier each), so shift + cashier narrow everything. Inside a shift, channels/apps and payment methods are separate
/// totals — a channel/app filter together with a payment filter has no such number (KPIs «—», <see cref="IsCrossed"/>);
/// the section without that dimension keeps its full numbers with a note.
/// </summary>
public class SalesFilter
{
    public const string RangeDay = "day";
    public const string RangeWeek = "week";
    public const string RangeMonth = "month";
    public const string RangeQuarter = "quarter";
    public const string RangeYear = "year";
    public const string RangeCustom = "custom";
    public static readonly string[] Ranges = { RangeDay, RangeWeek, RangeMonth, RangeQuarter, RangeYear, RangeCustom };

    // ---- daily page ----
    /// <summary>The one branch of the daily page (null = the caller's first branch).</summary>
    public int? Branch { get; set; }

    /// <summary>yyyy-MM-dd: the daily page's day / the summary's anchor day (default today; never after today).</summary>
    public string? Date { get; set; }

    // ---- summary page ----
    /// <summary>Summary branches (multi-select; empty = every branch in scope).</summary>
    public List<int> Br { get; set; } = new();
    public string? Range { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }

    // ---- shared ----
    /// <summary>SalesText.ShiftKey.</summary>
    public string? Shift { get; set; }
    /// <summary>The cashier's user id (2026-10-24: cashiers are system users).</summary>
    public string? Cashier { get; set; }
    /// <summary>SalesText.PaymentKey.</summary>
    public string? Pay { get; set; }
    /// <summary>SalesText.ChannelKey.</summary>
    public string? Channel { get; set; }
    public int? App { get; set; }

    public DateOnly Day => ParseDate(Date) ?? AppClock.Today;
    public SalesShift? ShiftValue => SalesText.ParseShift(Shift);
    public SalesPaymentMethod? PayValue => SalesText.ParsePayment(Pay);

    /// <summary>An app chip narrows the delivery-apps channel, so an app implies Channel = apps.</summary>
    public SalesChannel? ChannelValue => App is not null ? SalesChannel.DeliveryApps : SalesText.ParseChannel(Channel);

    public bool HasChannelGroup => ChannelValue is not null;
    public bool HasPaymentGroup => PayValue is not null;
    public bool HasCashierGroup => ShiftValue is not null || Cashier is not null;

    /// <summary>A channel/app filter AND a payment filter — that number does not exist (both are shift totals).</summary>
    public bool IsCrossed => HasChannelGroup && HasPaymentGroup;

    public SalesFilter Normalize(bool summary)
    {
        var today = AppClock.Today;
        var day = ParseDate(Date);
        Date = day is null || day > today ? null : day.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Shift = SalesText.ParseShift(Shift) is { } s ? SalesText.ShiftKey(s) : null;
        Pay = SalesText.ParsePayment(Pay) is { } p ? SalesText.PaymentKey(p) : null;
        Channel = SalesText.ParseChannel(Channel) is { } c ? SalesText.ChannelKey(c) : null;
        if (App is not null)
            Channel = SalesText.ChannelKey(SalesChannel.DeliveryApps);
        Cashier = string.IsNullOrWhiteSpace(Cashier) || Cashier.Length > 450 ? null : Cashier.Trim();
        if (App is <= 0) App = null;
        Br = Br.Where(b => b > 0).Distinct().ToList();

        if (summary)
        {
            Range = Ranges.Contains(Range) ? Range : RangeMonth;
            var from = ParseDate(From);
            var to = ParseDate(To);
            if (Range == RangeCustom && (from is null || to is null))
                Range = RangeMonth;
            if (Range == RangeCustom)
            {
                if (to > today) to = today;
                if (from > to) (from, to) = (to, from);
                if (to!.Value.DayNumber - from!.Value.DayNumber > 731) from = to.Value.AddDays(-731);
                From = from!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                To = to.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            else
            {
                From = null;
                To = null;
            }
            Branch = null;
        }
        else
        {
            Range = null;
            From = null;
            To = null;
            Br.Clear();
        }
        return this;
    }

    /// <summary>The summary period (inclusive) and the same-length period right before it (for the deltas / dashed trend).</summary>
    public (DateOnly From, DateOnly To, DateOnly PrevFrom, DateOnly PrevTo) Period()
    {
        var today = AppClock.Today;
        var anchor = Day;
        DateOnly from, to;
        switch (Range)
        {
            case RangeDay: from = to = anchor; break;
            case RangeWeek:
                from = anchor.AddDays(-(((int)anchor.DayOfWeek - (int)AppClock.FirstDayOfWeek + 7) % 7));
                to = from.AddDays(6);
                break;
            case RangeQuarter:
                from = new DateOnly(anchor.Year, (anchor.Month - 1) / 3 * 3 + 1, 1);
                to = from.AddMonths(3).AddDays(-1);
                break;
            case RangeYear:
                from = new DateOnly(anchor.Year, 1, 1);
                to = new DateOnly(anchor.Year, 12, 31);
                break;
            case RangeCustom:
                from = ParseDate(From) ?? anchor;
                to = ParseDate(To) ?? anchor;
                break;
            default:
                from = new DateOnly(anchor.Year, anchor.Month, 1);
                to = from.AddMonths(1).AddDays(-1);
                break;
        }
        if (to > today) to = today;
        if (from > to) from = to;

        DateOnly prevFrom, prevTo;
        switch (Range)
        {
            case RangeMonth: prevFrom = from.AddMonths(-1); prevTo = prevFrom.AddMonths(1).AddDays(-1); break;
            case RangeQuarter: prevFrom = from.AddMonths(-3); prevTo = prevFrom.AddMonths(3).AddDays(-1); break;
            case RangeYear: prevFrom = from.AddYears(-1); prevTo = new DateOnly(prevFrom.Year, 12, 31); break;
            default:
                var length = to.DayNumber - from.DayNumber + 1;
                prevTo = from.AddDays(-1);
                prevFrom = prevTo.AddDays(-(length - 1));
                break;
        }
        return (from, to, prevFrom, prevTo);
    }

    /// <summary>The anchor of the previous / next period (summary arrows) or the previous / next day (daily arrows).</summary>
    public DateOnly Step(int direction)
    {
        var d = Day;
        return Range switch
        {
            RangeWeek => d.AddDays(7 * direction),
            RangeMonth => d.AddMonths(direction),
            RangeQuarter => d.AddMonths(3 * direction),
            RangeYear => d.AddYears(direction),
            _ => d.AddDays(direction)
        };
    }

    public SalesFilter Clone() => new()
    {
        Branch = Branch, Date = Date, Br = new List<int>(Br), Range = Range, From = From, To = To,
        Shift = Shift, Cashier = Cashier, Pay = Pay, Channel = Channel, App = App
    };

    public SalesFilter With(Action<SalesFilter> change)
    {
        var copy = Clone();
        change(copy);
        return copy;
    }

    /// <summary>The query string ("?…" or ""), defaults left out — the same keys the filter form posts.</summary>
    public string ToQueryString()
    {
        var sb = new StringBuilder();
        void Add(string key, string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            sb.Append(sb.Length == 0 ? '?' : '&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }
        Add("branch", Branch?.ToString(CultureInfo.InvariantCulture));
        foreach (var b in Br)
            Add("br", b.ToString(CultureInfo.InvariantCulture));
        if (Range is not null && Range != RangeMonth)
            Add("range", Range);
        Add("date", Date);
        Add("from", From);
        Add("to", To);
        Add("shift", Shift);
        Add("cashier", Cashier);
        Add("pay", Pay);
        Add("channel", App is null ? Channel : null);
        Add("app", App?.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
