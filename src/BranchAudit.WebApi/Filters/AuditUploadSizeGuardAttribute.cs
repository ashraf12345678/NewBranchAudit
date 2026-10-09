using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace BranchAudit.WebApi.Filters;

/// <summary>
/// 2026-10-01: server-side fallback for an audit form POST bigger than
/// <see cref="AuditUploadLimits.MaxRequestBytes"/>. Without it the request dies while the form is
/// being read — inside [ValidateAntiForgeryToken] (a raw 400) or model binding (a 500) — so the
/// supervisor would just see an error page. This runs as an authorization filter ordered before
/// the antiforgery one, decides from the Content-Length header alone (nothing is read), and sends
/// the supervisor back to the form with a toast.
///
/// Create.cshtml already blocks an oversize submit in the browser before uploading; this only
/// matters if that check is bypassed. Caveat: the redirect is answered before the body has been
/// uploaded, and a browser still sending a large body can report a connection reset instead of
/// following it — the in-browser check is the primary guard.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AuditUploadSizeGuardAttribute : Attribute, IAuthorizationFilter, IOrderedFilter
{
    // After [Authorize]'s AuthorizeFilter (0), before RequestSizeLimit (900) and
    // ValidateAntiForgeryToken (1000).
    public int Order => 500;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var length = context.HttpContext.Request.ContentLength;
        if (length is null || length <= AuditUploadLimits.MaxRequestBytes || context.Result is not null)
            return;

        // The result short-circuits the pipeline before SaveTempDataFilter would run, so save
        // the toast explicitly.
        var tempData = context.HttpContext.RequestServices
            .GetRequiredService<ITempDataDictionaryFactory>()
            .GetTempData(context.HttpContext);
        tempData["ToastError"] = UiText.T(
            "حجم الصور أكبر من المسموح ({0} ميجابايت للزيارة كلها). قلّل عدد الصور أو حجمها وأعد إضافتها.",
            AuditUploadLimits.MaxRequestBytes / (1024 * 1024));
        tempData.Save();

        // visitId is on the form's action URL (asp-route-visitId in Create.cshtml), so it's
        // readable without touching the body.
        context.Result = int.TryParse(context.HttpContext.Request.Query["visitId"], out var visitId)
            ? new RedirectToActionResult("Create", "Audits", new { visitId })
            : new RedirectToActionResult("Calendar", "Visits", null);
    }
}
