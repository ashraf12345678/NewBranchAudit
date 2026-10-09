using Microsoft.Extensions.Localization;

namespace BranchAudit.WebApi.Localization;

/// <summary>
/// 2026-09-27: UI strings from C# code (controllers, services, view-model label helpers) —
/// UiText.T("النص العربي") / UiText.T("تم حذف {0}.", name). Same keys and resource file as @L[...]
/// in views (Resources/SharedResource.en.resx).
///
/// A static accessor instead of injecting IStringLocalizer everywhere: the localizer is a
/// culture-agnostic singleton (it reads CurrentUICulture on every call), and several callers are
/// static helpers (TimeAgoText, EmployeeRow.RoleLabel) that have no DI. Initialized once in
/// Program.cs; before that (or in design-time tools) it just returns the Arabic key, formatted.
///
/// Don't use it for text that gets *stored* (notification messages, comment bodies) — that would
/// freeze the actor's language for every reader.
/// </summary>
public static class UiText
{
    private static IStringLocalizer? _localizer;

    public static void Initialize(IStringLocalizer<SharedResource> localizer) => _localizer = localizer;

    public static string T(string key, params object?[] args)
    {
        if (_localizer is null)
            return args.Length == 0 ? key : string.Format(key, args);

        return args.Length == 0 ? _localizer[key].Value : _localizer[key, args!].Value;
    }

    /// <summary>
    /// 2026-10-01: for an Arabic text that needs a different English translation in another place
    /// (e.g. "خطورة عالية" = "High severity" on a failed item but "High Risk" as a score rating).
    /// Looks up the resx key "context|key"; when it isn't found (Arabic UI — there is no Arabic
    /// resx — or a missing English entry) it returns the plain Arabic key.
    /// </summary>
    public static string TContext(string context, string key)
    {
        if (_localizer is null)
            return key;

        var s = _localizer[$"{context}|{key}"];
        return s.ResourceNotFound ? key : s.Value;
    }
}
