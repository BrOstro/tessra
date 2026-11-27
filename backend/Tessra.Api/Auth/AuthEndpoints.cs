using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Tessra.Api.Common;
using Tessra.Api.Configuration;
using Tessra.Api.Security;

namespace Tessra.Api.Auth;

/// <summary>
/// Spike session auth: one configured admin password, HttpOnly SameSite cookie. Replaced by
/// ASP.NET Core Identity and the bootstrap-secret setup flow in A05.
/// </summary>
public static class AuthEndpoints
{
    public const string LoginRateLimit = "login";

    public sealed record LoginRequest(string Password);

    public sealed record Me(Guid Id, string Name);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth");
        auth.MapPost("/login", LoginAsync).RequireRateLimiting(LoginRateLimit).DisableAntiforgery();
        auth.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).DisableAntiforgery();
        auth.MapGet("/me", (ClaimsPrincipal user) =>
            new Me(Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), user.Identity!.Name ?? "admin"))
            .RequireAuthorization();
    }

    private static async Task<IResult> LoginAsync(LoginRequest request, HttpContext ctx, IOptions<TessraOptions> options, AdminAccount admin)
    {
        if (!SecretTokens.FixedTimeEquals(request.Password ?? "", options.Value.Spike.AdminPassword))
        {
            return ApiProblems.Result(StatusCodes.Status401Unauthorized, "invalid_credentials", "Incorrect password.");
        }
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(TessraClaims.Scope, TessraClaims.UploadCreate),
            new Claim(TessraClaims.Scope, TessraClaims.FilesRead),
            new Claim(TessraClaims.Scope, TessraClaims.FilesWrite),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return Results.NoContent();
    }
}
