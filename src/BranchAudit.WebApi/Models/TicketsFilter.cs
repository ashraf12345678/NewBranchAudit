using System.Globalization;
using System.Text;
using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-10-13: THE filter of the Tickets page — bound from the query string by Tickets/Index, Tickets/Results and
/// Tickets/Stats alike, so a refresh / bookmark / shared link opens the same view. Applied only by
/// Services/TicketListQuery (never write the filtering twice). <see cref="Normalize"/> maps the old dashboard deep links
/// (?severity=High, ?openOnly=true) into the new fields.
/// Stats depend on <see cref="Range"/> + <see cref="City"/> + <see cref="Branch"/> only; every other field is table-only.
/// </summary>
public class TicketsFilter
{
    public const int PageSize = 25;

    /// <summary>Status tab: null = all; a TicketStatus name; or <see cref="StatusActive"/> (every not-closed ticket).</summary>
    public string? Status { get; set; }

    /// <summary>«المفتوحة فقط» (= the old ?openOnly=true): Status != Closed && != Rejected — the same open definition everywhere.</summary>
    public const string StatusActive = "active";

    /// <summary>«بانتظار اعتماد الإغلاق» (the KPI card): Services/ClosureQueue.AwaitingClosure — never re-derived here.</summary>
    public const string StatusAwaitingClose = "closing";

    public static readonly string[] TabStatuses =
        { nameof(TicketStatus.Open), nameof(TicketStatus.InProgress), nameof(TicketStatus.Resolved), nameof(TicketStatus.Reopened), nameof(TicketStatus.Closed) };

    /// <summary>Severity toggles (multi-select): SeverityLevel names.</summary>
    public List<string> Sev { get; set; } = new();

    public string? City { get; set; }
    public int? Branch { get; set; }
    public int? Type { get; set; }

    /// <summary>«المسؤول / القسم»: <see cref="HandlerBranchManager"/> (no department → the branch manager) or "d{departmentId}".</summary>
    public string? Handler { get; set; }
    public const string HandlerBranchManager = "bm";

    /// <summary>CreatedAt range in business dates (yyyy-MM-dd), inclusive.</summary>
    public string? From { get; set; }
    public string? To { get; set; }

    public bool Overdue { get; set; }

    /// <summary>«بانتظار قراري»: the rows where the caller can act right now (the same rules as the row buttons).</summary>
    public bool Mine { get; set; }

    public string? Q { get; set; }

    /// <summary>id | branch | severity | sla; null = newest first.</summary>
    public string? Sort { get; set; }
    public string? Dir { get; set; }
    public int Page { get; set; } = 1;

    /// <summary>Stats period — the same values as the other homes (ExecutiveRanges).</summary>
    public string? Range { get; set; }

    // ---- legacy deep links (dashboard stat boxes, 2026-09-16) ----
    public SeverityLevel? Severity { get; set; }
    public bool OpenOnly { get; set; }

    public static readonly string[] SortKeys = { "id", "branch", "severity", "sla" };

    public DateOnly? FromDate => ParseDate(From);
    public DateOnly? ToDate => ParseDate(To);
    public int? HandlerDepartmentId =>
        Handler is { Length: > 1 } h && h[0] == 'd' && int.TryParse(h[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>Cleans every field (unknown values dropped) and folds the legacy links in. Call once after binding.</summary>
    public TicketsFilter Normalize()
    {
        if (Severity.HasValue)
            Sev.Add(Severity.Value.ToString());
        if (OpenOnly && string.IsNullOrEmpty(Status))
            Status = StatusActive;
        Severity = null;
        OpenOnly = false;

        Sev = Sev.Where(s => Enum.TryParse<SeverityLevel>(s, out var lvl) && Enum.IsDefined(lvl) && lvl.ToString() == s)
            .Distinct().ToList();
        if (Status != StatusActive && Status != StatusAwaitingClose && !TabStatuses.Contains(Status))
            Status = null;
        City = string.IsNullOrWhiteSpace(City) ? null : City.Trim();
        if (Handler != HandlerBranchManager && HandlerDepartmentId is null)
            Handler = null;
        From = FromDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        To = ToDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Q = string.IsNullOrWhiteSpace(Q) ? null : Q.Trim();
        if (Q is { Length: > 100 })
            Q = Q[..100];
        if (!SortKeys.Contains(Sort))
            Sort = null;
        Dir = Sort is null ? null : Dir == "asc" ? "asc" : "desc";
        if (Page < 1)
            Page = 1;
        Range = ExecutiveRanges.Normalize(Range);
        return this;
    }

    public TicketsFilter Clone() => new()
    {
        Status = Status, Sev = new List<string>(Sev), City = City, Branch = Branch, Type = Type, Handler = Handler,
        From = From, To = To, Overdue = Overdue, Mine = Mine, Q = Q, Sort = Sort, Dir = Dir, Page = Page, Range = Range
    };

    /// <summary>A copy changed by <paramref name="change"/>, back on page 1 unless the change sets the page itself.</summary>
    public TicketsFilter With(Action<TicketsFilter> change, bool keepPage = false)
    {
        var copy = Clone();
        if (!keepPage)
            copy.Page = 1;
        change(copy);
        return copy;
    }

    /// <summary>The query string ("?…" or "") — the same keys the form posts, defaults left out.</summary>
    public string ToQueryString()
    {
        var sb = new StringBuilder();
        void Add(string key, string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            sb.Append(sb.Length == 0 ? '?' : '&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }

        if (Range != ExecutiveRanges.Month)
            Add("range", Range);
        Add("status", Status);
        foreach (var s in Sev)
            Add("sev", s);
        Add("city", City);
        Add("branch", Branch?.ToString(CultureInfo.InvariantCulture));
        Add("type", Type?.ToString(CultureInfo.InvariantCulture));
        Add("handler", Handler);
        Add("from", From);
        Add("to", To);
        if (Overdue) Add("overdue", "true");
        if (Mine) Add("mine", "true");
        Add("q", Q);
        Add("sort", Sort);
        Add("dir", Sort is null ? null : Dir);
        if (Page > 1)
            Add("page", Page.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>Number of table-only filters set (drives «مسح الكل»). Period/city/branch are counted too when set.</summary>
    public bool HasAnyFilter => Status is not null || Sev.Count > 0 || City is not null || Branch.HasValue || Type.HasValue
        || Handler is not null || From is not null || To is not null || Overdue || Mine || Q is not null;

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
