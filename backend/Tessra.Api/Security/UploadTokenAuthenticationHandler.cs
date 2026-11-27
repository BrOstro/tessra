using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Tessra.Api.Common;
using Tessra.Api.Configuration;

namespace Tessra.Api.Security;

/// <summary>
/// Spike stand-in for issued API tokens: accepts the single configured upload token as a
/// Bearer credential with only the upload:create scope.
/// </summary>
public sealed class UploadTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<TessraOptions> tessra,
    AdminAccount admin) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "UploadToken";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }
        var presented = header["Bearer ".Length..].Trim();
        if (!SecretTokens.FixedTimeEquals(presented, tessra.Value.Spike.UploadToken))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid token."));
        }
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new Claim(TessraClaims.Scope, TessraClaims.UploadCreate),
        ], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        await ApiProblems.Write(Context, StatusCodes.Status401Unauthorized, "unauthorized",
            "A valid upload token is required. Check the Authorization header in your upload profile.");
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ApiProblems.Write(Context, StatusCodes.Status403Forbidden, "forbidden", "This token does not grant the required scope.");
}
