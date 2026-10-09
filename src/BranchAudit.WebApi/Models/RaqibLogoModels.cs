namespace BranchAudit.WebApi.Models;

// 2026-09-30: app brand (Raqib logo) — parameters for Views/Shared/_RaqibLogo.cshtml and
// Views/Shared/_RaqibSymbol.cshtml. Not the client's company logo (CompanySettingsController).

/// <summary>Size: "sidebar" or "login". ShowText = false renders the symbol only (collapsed sidebar / top bar).</summary>
public record RaqibLogoModel(string Size = "sidebar", bool ShowText = true, string? Class = null);

/// <summary>Width in px (height follows the 80×64 viewBox).</summary>
public record RaqibSymbolModel(int Width, string? Class = null);
