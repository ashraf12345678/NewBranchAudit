using System.Diagnostics;
using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BranchAudit.WebApi.Filters;

/// <summary>
/// 2026-10-21: an unhandled exception in a fetch call (X-Requested-With: fetch) used to end as a bare 500 (an HTML
/// error page in production) that the task scripts could only show as «حصل خطأ، جرّب تاني». The real exception was
/// logged only by the exception middleware, so nobody could match it to what the user saw. Now the exception is
/// logged here with a reference number (the request's trace id), and the script gets <c>{ error, reference }</c> —
/// a clear Arabic message that quotes the same number. Plain (non-fetch) requests are left to the normal error page.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class FetchJsonErrorAttribute : Attribute, IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var http = context.HttpContext;
        if (context.ExceptionHandled || http.Request.Headers["X-Requested-With"] != "fetch")
            return;

        var reference = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger<FetchJsonErrorAttribute>();
        logger.LogError(context.Exception, "Fetch request {Method} {Path} failed (reference {Reference}, user {User})",
            http.Request.Method, http.Request.Path, reference, http.User.Identity?.Name);

        context.Result = new ObjectResult(new
        {
            error = UiText.T("حصل خطأ في السيرفر ومتحفظش التغيير. لو اتكرر، ابعت رقم المرجع ده للدعم الفني: {0}", reference),
            reference
        })
        { StatusCode = StatusCodes.Status500InternalServerError };
        context.ExceptionHandled = true;
    }
}
