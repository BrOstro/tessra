using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Tessra.Api.Data;
using Tessra.Api.Security;

namespace Tessra.Api.Auth;

/// <summary>A browser session carries every scope for its owner.</summary>
public sealed class SessionClaimsFactory(UserManager<User> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<User>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(User user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaims(TessraClaims.AllScopes.Select(s => new Claim(TessraClaims.Scope, s)));
        return identity;
    }
}

public static class SessionValidation
{
    /// <summary>
    /// Rejects a session cookie once its user's security stamp changes (password change or reset),
    /// checked on every request so other sessions end immediately.
    /// </summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        var users = ctx.HttpContext.RequestServices.GetRequiredService<UserManager<User>>();
        var stampClaim = users.Options.ClaimsIdentity.SecurityStampClaimType;
        var user = ctx.Principal is null ? null : await users.GetUserAsync(ctx.Principal);
        if (user is null || user.SecurityStamp != ctx.Principal!.FindFirstValue(stampClaim))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }
}
