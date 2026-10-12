using Microsoft.AspNetCore.Html;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-09-30: a dashboard KPI card with a "slide" description face — Views/Shared/_KpiCard.cshtml.
/// <paramref name="Description"/> is already localized; "|" separates the lines that are revealed one by one.
/// <paramref name="Front"/> is the card body under the title row (the number, bar, delta…).
/// <paramref name="Href"/> null renders a focusable &lt;div&gt; instead of a link.
/// <paramref name="Danger"/> (2026-10-12, theme v2): the danger card style + a red dot with a soft ring (high-severity / overdue).
/// </summary>
public record KpiCardModel(
    string Id,
    string Title,
    string Icon,
    string IconChipClass,
    string Description,
    IHtmlContent Front,
    string? Href = null,
    bool Danger = false);
