using System.Globalization;

namespace BranchAudit.WebApi.Localization;

/// <summary>
/// 2026-09-27: UI language (Arabic default, English optional), picked per browser via a cookie
/// set by CultureController.Set.
///
/// Only CurrentUICulture is switched (which is what IStringLocalizer reads) — CurrentCulture is
/// deliberately left alone. Switching the formatting culture to "ar" would change how decimals
/// are model-bound (Weight, PointsPerUnit…) and how dates render, so numbers/dates keep behaving
/// exactly as before in both languages.
///
/// UI strings: views use @L["النص العربي"] (injected in _ViewImports). The Arabic text itself is
/// the resource key, so Arabic needs no resource file; English translations live in
/// Resources/SharedResource.en.resx. A key missing there just shows the Arabic.
///
/// User-entered data (branch/template/category/department/ticket-type names, question text) has
/// optional *En columns — display it through Pick(arabic, english).
/// </summary>
public static class UiLanguage
{
    public const string CookieName = ".BranchAudit.UiLang";
    public const string Arabic = "ar";
    public const string English = "en";

    public static bool IsEnglish =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == English;

    /// <summary>Value for &lt;html lang&gt;.</summary>
    public static string Lang => IsEnglish ? English : Arabic;

    /// <summary>Value for &lt;html dir&gt;.</summary>
    public static string Dir => IsEnglish ? "ltr" : "rtl";

    /// <summary>The English value when the UI is English and one was entered, otherwise the Arabic.</summary>
    public static string Pick(string arabic, string? english) =>
        IsEnglish && !string.IsNullOrWhiteSpace(english) ? english : arabic;

    public static bool IsSupported(string? lang) => lang is Arabic or English;

    /// <summary>Sets CurrentUICulture for the rest of the request from the language cookie.</summary>
    public static IApplicationBuilder UseUiLanguage(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var lang = context.Request.Cookies[CookieName] == English ? English : Arabic;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
            await next();
        });
}
