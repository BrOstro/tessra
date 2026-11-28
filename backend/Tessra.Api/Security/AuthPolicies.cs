using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace Tessra.Api.Security;

public static class AuthPolicies
{
    public const string Upload = "upload";
    public const string FilesRead = "files:read";
    public const string FilesWrite = "files:write";
    public const string SharesCreate = "shares:create";
    /// <summary>Signed-in browser session only; API tokens are refused.</summary>
    public const string Session = "session";

    public static void AddTessraPolicies(this AuthorizationOptions o)
    {
        o.AddPolicy(Upload, p => p.RequireAuthenticatedUser().RequireClaim(TessraClaims.Scope, TessraClaims.UploadCreate));
        o.AddPolicy(FilesRead, p => p.RequireAuthenticatedUser().RequireClaim(TessraClaims.Scope, TessraClaims.FilesRead));
        o.AddPolicy(FilesWrite, p => p.RequireAuthenticatedUser().RequireClaim(TessraClaims.Scope, TessraClaims.FilesWrite));
        o.AddPolicy(SharesCreate, p => p.RequireAuthenticatedUser().RequireClaim(TessraClaims.Scope, TessraClaims.SharesCreate));
        o.AddPolicy(Session, p => p.RequireAuthenticatedUser()
            .RequireAssertion(ctx => ctx.User.Identity?.AuthenticationType == IdentityConstants.ApplicationScheme));
    }
}
