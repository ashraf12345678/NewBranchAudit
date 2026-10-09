using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace BranchAudit.WebApi.Filters;

/// <summary>
/// 2026-10-02: the same idea as <see cref="AuditUploadSizeGuardAttribute"/>, parameterized — a POST
/// whose Content-Length is above <see cref="MaxBytes"/> is turned into a redirect back to
/// <see cref="Controller"/>/<see cref="Action"/> with a toast, decided from the header alone (nothing is
/// read), instead of dying inside antiforgery/model binding with a raw 400/500. Pair it with a
/// [RequestSizeLimit] a little above MaxBytes. Used by the assessment question image upload.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequestSizeGuardAttribute : Attribute, IAuthorizationFilter, IOrderedFilter
{
    public RequestSizeGuardAttribute(long maxBytes, string controller, string action)
    {
        MaxBytes = maxBytes;
        Controller = controller;
        Action = action;
    }

    public long MaxBytes { get; }
    public string Controller { get; }
    public string Action { get; }

    // After [Authorize]'s AuthorizeFilter (0), before RequestSizeLimit (900) and ValidateAntiForgeryToken (1000).
    public int Order => 500;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var length = context.HttpContext.Request.ContentLength;
        if (length is null || length <= MaxBytes || context.Result is not null)
            return;

        var tempData = context.HttpContext.RequestServices
            .GetRequiredService<ITempDataDictionaryFactory>()
            .GetTempData(context.HttpContext);
        tempData["ToastError"] = UiText.T("حجم الملف أكبر من المسموح ({0} ميجابايت).", Math.Max(1, MaxBytes / (1024 * 1024)));
        tempData.Save();

        context.Result = new RedirectToActionResult(Action, Controller, null);
    }
}
