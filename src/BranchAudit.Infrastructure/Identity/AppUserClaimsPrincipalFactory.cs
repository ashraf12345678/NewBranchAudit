using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace BranchAudit.Infrastructure.Identity;

/// <summary>
/// 2026-10-02: puts ApplicationUser.MustChangePassword into the auth cookie as a claim, so the
/// "change your temporary password first" gate (WebApi MustChangePasswordMiddleware) doesn't hit the
/// database on every request. The cookie is rebuilt through this factory on sign-in, on
/// RefreshSignInAsync (after ChangePassword) and whenever the security stamp is revalidated.
/// </summary>
public class AppUserClaimsPrincipalFactory : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>
{
    public const string MustChangePasswordClaim = "branchaudit:must_change_password";

    public AppUserClaimsPrincipalFactory(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        IOptions<IdentityOptions> options)
        : base(userManager, roleManager, options)
    {
    }

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (user.MustChangePassword)
            identity.AddClaim(new Claim(MustChangePasswordClaim, "true"));
        return identity;
    }
}
