using Microsoft.AspNetCore.Html;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-10-06: the shared role-home header (Views/Shared/_HomeHeader.cshtml) — the greeting card (dark-green
/// .bh-greet with the .bm-ring) + the KPI cards (.bh-card .bh-kpi). Extracted from Dashboard/BranchHome (whose
/// markup it reproduces exactly) and used by BranchHome and the Maintenance home. Every future role home should use
/// it instead of building its own header.
/// Variant: <see cref="HomeHeaderVariant.BranchHome"/> = the original BranchHome hero (lives inside .bh-layout,
/// greeting 1.4fr + a 3-card grid); <see cref="HomeHeaderVariant.Row"/> = a standalone row, greeting 1.5fr + 4 cards
/// (xl), greeting full width + 2×2 (md), stacked (phone) — .bh-hero--row in site.css.
/// </summary>
public class HomeHeaderModel
{
    public HomeHeaderVariant Variant { get; set; } = HomeHeaderVariant.BranchHome;

    /// <summary>aria-label of the greeting section.</summary>
    public string AriaLabel { get; set; } = string.Empty;

    /// <summary>«صباح الخير يا X» / «مساء الخير يا X» (the 👋 is added by the partial).</summary>
    public string Greeting { get; set; } = string.Empty;

    /// <summary>2026-10-13: false = a page title instead of a greeting (Tickets page): no 👋.</summary>
    public bool Wave { get; set; } = true;

    /// <summary>The lines under the greeting (BranchHome: rank + «عندك N حاجات»; maintenance: the action line).</summary>
    public IHtmlContent? Lines { get; set; }

    // ---- Ring ----
    /// <summary>0–100; null or 0 = no arc.</summary>
    public double? RingPercent { get; set; }
    /// <summary>--rgb-* token for the arc color.</summary>
    public string RingToneVar { get; set; } = "--rgb-text-faint";
    /// <summary>Text inside the ring (e.g. "88%" or «—»); null → <see cref="RingEmptyText"/> in the smaller empty style.</summary>
    public string? RingValueText { get; set; }
    public string RingEmptyText { get; set; } = "—";
    public string RingAriaLabel { get; set; } = string.Empty;

    public List<HomeHeaderStat> Stats { get; set; } = new();

    /// <summary>2026-10-13 (executive home): a block on the end side of the greeting card (after a divider), e.g. «المؤشر العام».</summary>
    public IHtmlContent? Aside { get; set; }
}

public enum HomeHeaderVariant
{
    BranchHome = 0,
    Row = 1,
    /// <summary>2026-10-13: the greeting card alone, full width, larger ring (executive home — its KPI cards sit under the tabs).</summary>
    Wide = 2
}

/// <summary>One KPI card: label, value, optional hint line, optional link (the whole card becomes the link).</summary>
public class HomeHeaderStat
{
    public string Label { get; set; } = string.Empty;
    public IHtmlContent Value { get; set; } = HtmlString.Empty;
    /// <summary>Muted "no value" look (BranchHome's «-» state).</summary>
    public bool ValueEmpty { get; set; }
    public IHtmlContent? Hint { get; set; }
    /// <summary>Color utility for the hint line (e.g. text-[rgb(var(--rgb-text-faint))]).</summary>
    public string? HintClass { get; set; }
    public string? Href { get; set; }

    public static IHtmlContent Text(string text) => new HtmlString(System.Net.WebUtility.HtmlEncode(text));
}
