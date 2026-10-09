// Kept in the root namespace on purpose: with ResourcesPath = "Resources", the localizer looks up
// Resources/SharedResource.<culture>.resx (a namespace suffix would add a sub-folder).
namespace BranchAudit.WebApi;

/// <summary>2026-09-27: marker type for IStringLocalizer&lt;SharedResource&gt; — the single resource
/// set for all UI strings. See Localization/UiLanguage.</summary>
public class SharedResource
{
}
