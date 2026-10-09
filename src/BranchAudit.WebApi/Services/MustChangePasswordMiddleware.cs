using BranchAudit.Infrastructure.Identity;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02: a signed-in user with a temporary password (ApplicationUser.MustChangePassword, carried
/// in the cookie as <see cref="AppUserClaimsPrincipalFactory.MustChangePasswordClaim"/>) can't use the
/// app until they change it: every request goes to Account/ChangePassword, except that page, Logout,
/// the language switch and SetPassword (an invite link opened in the same browser). Static files never
/// get here (UseStaticFiles runs first). Non-navigation requests (fetch/XHR/JSON, SignalR) get 403
/// instead of a redirect they couldn't follow.
/// </summary>
public class MustChangePasswordMiddleware
{
    private static readonly PathString[] AllowedPaths =
    {
        "/Account/ChangePassword",
        "/Account/Logout",
        "/Account/SetPassword",
        "/Culture/Set",
        "/Error"
    };

    private readonly RequestDelegate _next;

    public MustChangePasswordMiddleware(RequestDelegate next) => _next = next;

    public Task InvokeAsync(HttpContext context)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated != true
            || !user.HasClaim(AppUserClaimsPrincipalFactory.MustChangePasswordClaim, "true")
            || AllowedPaths.Any(p => context.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
        {
            return _next(context);
        }

        if (IsNonNavigationRequest(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect($"{context.Request.PathBase}/Account/ChangePassword");
        return Task.CompletedTask;
    }

    private static bool IsNonNavigationRequest(HttpRequest request)
    {
        if (string.Equals(request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
            return true;
        if (request.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (request.Path.StartsWithSegments("/api") || request.Path.StartsWithSegments("/hubs"))
            return true;
        // Browsers send Sec-Fetch-Mode: navigate for page loads and form posts, cors/same-origin for fetch().
        var fetchMode = request.Headers["Sec-Fetch-Mode"].ToString();
        return fetchMode.Length > 0 && !string.Equals(fetchMode, "navigate", StringComparison.OrdinalIgnoreCase);
    }
}
