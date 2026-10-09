namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-03: appsettings «Company» section — fallbacks for the printable assessment report
/// (AssessmentResults/Report). The admin-uploaded logo and the company name saved in CompanySettings
/// (ICompanyLogoService) win; these values are used only when nothing is saved there.
/// WatermarkText has no DB home, so it always comes from here (through the localizer, so the default
/// Arabic text has an English version).
/// </summary>
public class CompanyOptions
{
    public const string SectionName = "Company";

    public string? Name { get; set; }

    /// <summary>Web path under wwwroot (e.g. "/img/company-logo.png"). A missing file = name only, never a broken image.</summary>
    public string? LogoPath { get; set; } = "/img/company-logo.png";

    public string? WatermarkText { get; set; } = "سري — للاستخدام الداخلي";
}
