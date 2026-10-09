using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02: a branch name as it reads in a title — «فرع المهندسين» in Arabic, "Engineers Branch"
/// in English. One place so pages can't disagree. A name that already carries the word (first word
/// «فرع», or last word "Branch") is left as is, so «فرع الدقي» never becomes «فرع فرع الدقي».
/// Both checks run regardless of UI language, since an English UI shows the Arabic name when no
/// NameEn was entered.
/// </summary>
public static class BranchDisplay
{
    private static readonly char[] Spaces = { ' ', '\t', ' ' };

    public static string WithPrefix(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0)
            return n;

        var words = n.Split(Spaces, StringSplitOptions.RemoveEmptyEntries);
        if (words[0] == "فرع" || words[^1].Equals("Branch", StringComparison.OrdinalIgnoreCase))
            return n;

        // English: "{0} Branch" (resx "BranchDisplay|فرع {0}") — the plain "فرع {0}" key is already
        // "Branch {0}" for other pages.
        return string.Format(UiText.TContext("BranchDisplay", "فرع {0}"), n);
    }
}
