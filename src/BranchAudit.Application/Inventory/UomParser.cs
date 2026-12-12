using System.Globalization;
using System.Text.RegularExpressions;

namespace BranchAudit.Application.Inventory;

/// <summary>What UomParser could read from a UOM text. Any part it could not read unambiguously is null.</summary>
/// <param name="Issue">Null when fully parsed; else a short English code of what is missing (the import report shows it).</param>
public sealed record UomParse(string? PackLabel, decimal? PackSize, string? BaseUnit, string? Issue)
{
    public bool IsComplete => Issue is null;
}

/// <summary>
/// 2026-11-22: Inventory — THE reading of the sheet's free-text UOM («pcs», «gram», «LTR», «1box*1000», «1gal*1.5L»,
/// «1bag*1KG», «1pkt*20gm», …). Never guesses: a part that is not written is left null and reported.
///   • a single known unit word → BaseUnit only (no pack);
///   • «1{label}*{size}{unit}» → PackLabel / PackSize / BaseUnit (label and unit optional, reported when missing);
///   • anything else («1box10pkt», «1pc*24pcs (250ml)») → nothing parsed.
/// Stock is still counted in the UOM unit as written; these fields are only for later recipe conversion.
/// </summary>
public static partial class UomParser
{
    /// <summary>Known unit spellings → the normalized unit.</summary>
    private static readonly Dictionary<string, string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pcs"] = "pcs", ["pc"] = "pcs",
        ["g"] = "g", ["gm"] = "g", ["gram"] = "g", ["grams"] = "g",
        ["kg"] = "kg",
        ["ml"] = "ml",
        ["l"] = "L", ["ltr"] = "L", ["liter"] = "L", ["litre"] = "L",
        ["pkt"] = "pkt",
        ["roll"] = "roll",
        ["sheet"] = "sheet"
    };

    [GeneratedRegex(@"^1\s*([a-z]*)\s*\*\s*(\d+(?:\.\d+)?)\s*([a-z]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackPattern();

    /// <summary>The UOM text as stored: trimmed, «Pcs» → «pcs» (anything else verbatim).</summary>
    public static string Clean(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        return string.Equals(t, "pcs", StringComparison.OrdinalIgnoreCase) ? "pcs" : t;
    }

    public static UomParse Parse(string? text)
    {
        var t = Clean(text);
        if (t.Length == 0)
            return new UomParse(null, null, null, "empty");

        if (Units.TryGetValue(t, out var simple))
            return new UomParse(null, null, simple, null);

        var m = PackPattern().Match(t);
        if (!m.Success)
            return new UomParse(null, null, null, "unreadable");

        var label = m.Groups[1].Value.Length == 0 ? null : m.Groups[1].Value.ToLowerInvariant();
        var size = decimal.Parse(m.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var unitText = m.Groups[3].Value;
        string? unit = null;
        if (unitText.Length > 0 && !Units.TryGetValue(unitText, out unit))
            return new UomParse(label, size, null, "unknown unit");
        if (size <= 0)
            return new UomParse(label, null, unit, "zero size");

        var issue = (label, unit) switch
        {
            (null, null) => "no pack label, no unit",
            (null, _) => "no pack label",
            (_, null) => "no unit",
            _ => null
        };
        return new UomParse(label, size, unit, issue);
    }
}

/// <summary>2026-11-22: item / section names — THE cleaning (stored) and matching (re-import) rule.</summary>
public static partial class ItemNames
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Stored form: trimmed, inner runs of spaces collapsed to one.</summary>
    public static string Clean(string? name) => Spaces().Replace((name ?? string.Empty).Trim(), " ");

    /// <summary>Matching key: <see cref="Clean"/> + upper case (invariant). Two names with the same key are the same item.</summary>
    public static string Key(string? name) => Clean(name).ToUpperInvariant();
}
