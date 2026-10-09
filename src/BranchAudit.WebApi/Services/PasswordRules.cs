using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Identity;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02: the live Identity password rules (IdentityOptions.Password), turned into the checklist
/// the password fields show (Views/Shared/_PasswordFields) and the settings the «توليد» generator in
/// wwwroot/js/password-fields.js has to satisfy. Read from the options, never hardcoded, so the hint
/// can't drift from what UserManager actually enforces.
/// </summary>
public static class PasswordRules
{
    /// <summary>One checklist line. Kind is what the client-side checker tests: length/digit/lower/upper/symbol/unique.</summary>
    public record Rule(string Kind, int Value, string Text);

    public static IReadOnlyList<Rule> From(PasswordOptions o)
    {
        var rules = new List<Rule> { new("length", o.RequiredLength, UiText.T("{0} أحرف على الأقل", o.RequiredLength)) };
        if (o.RequireUppercase) rules.Add(new("upper", 1, UiText.T("حرف إنجليزي كابيتال (A-Z)")));
        if (o.RequireLowercase) rules.Add(new("lower", 1, UiText.T("حرف إنجليزي سمول (a-z)")));
        if (o.RequireDigit) rules.Add(new("digit", 1, UiText.T("رقم (0-9)")));
        if (o.RequireNonAlphanumeric) rules.Add(new("symbol", 1, UiText.T("رمز زي ! @ # $")));
        if (o.RequiredUniqueChars > 1) rules.Add(new("unique", o.RequiredUniqueChars, UiText.T("{0} حروف مختلفة على الأقل", o.RequiredUniqueChars)));
        return rules;
    }
}
