using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Tessra.Api.Common;
using Tessra.Api.Data;
using Tessra.Api.Security;

namespace Tessra.Api.Auth;

/// <summary>API token management. Session only, so a token can never mint or revoke tokens.</summary>
public static class TokenEndpoints
{
    public sealed record CreateTokenRequest(string Name, string[] Scopes, int? ExpiresInDays, int? LinkExpiresInDays);

    public sealed record TokenItem(Guid Id, string Name, string Identifier, string[] Scopes, DateTime CreatedAt, DateTime? ExpiresAt, int? LinkExpiresInDays, DateTime? LastUsedAt, DateTime? RevokedAt);

    public sealed record CreatedToken(Guid Id, string Name, string Identifier, string[] Scopes, DateTime CreatedAt, DateTime? ExpiresAt, int? LinkExpiresInDays, string Token);

    public static void MapTokenEndpoints(this IEndpointRouteBuilder app)
    {
        var tokens = app.MapGroup("/api/v1/tokens").RequireAuthorization(AuthPolicies.Session);
        tokens.MapGet("/", ListAsync);
        tokens.MapPost("/", CreateAsync).DisableAntiforgery();
        tokens.MapDelete("/{id:guid}", RevokeAsync).DisableAntiforgery();
    }

    private static Guid OwnerId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, TessraDbContext db, CancellationToken ct)
    {
        var ownerId = OwnerId(user);
        var rows = await db.ApiTokens.Where(t => t.OwnerId == ownerId).OrderByDescending(t => t.Id).ToListAsync(ct);
        return Results.Ok(rows.Select(t => new TokenItem(
            t.Id, t.Name, t.Identifier, [.. ApiTokens.ParseScopes(t.Scopes)], t.CreatedAt, t.ExpiresAt, t.LinkExpiryDays, t.LastUsedAt, t.RevokedAt)));
    }

    private static async Task<IResult> CreateAsync(CreateTokenRequest request, ClaimsPrincipal user, TessraDbContext db, CancellationToken ct)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100)
        {
            return ApiProblems.Result(StatusCodes.Status400BadRequest, "token_name_invalid", "Name must be 1 to 100 characters.", new { maxLength = 100 });
        }
        var scopes = (request.Scopes ?? []).Distinct(StringComparer.Ordinal).ToArray();
        if (scopes.Length == 0 || scopes.Any(s => !TessraClaims.AllScopes.Contains(s)))
        {
            return ApiProblems.Result(StatusCodes.Status400BadRequest, "token_scopes_invalid",
                $"Scopes must be one or more of: {string.Join(", ", TessraClaims.AllScopes)}.");
        }
        if (request.ExpiresInDays is < 1 or > 3650)
        {
            return ApiProblems.Result(StatusCodes.Status400BadRequest, "token_expiry_invalid", "ExpiresInDays must be between 1 and 3650.", new { min = 1, max = 3650 });
        }
        if (request.LinkExpiresInDays is < 1 or > 3650)
        {
            return ApiProblems.Result(StatusCodes.Status400BadRequest, "token_link_expiry_invalid", "LinkExpiresInDays must be between 1 and 3650.", new { min = 1, max = 3650 });
        }
        if (request.LinkExpiresInDays is not null && !scopes.Contains(TessraClaims.SharesCreate))
        {
            return ApiProblems.Result(StatusCodes.Status400BadRequest, "token_link_expiry_requires_shares",
                $"LinkExpiresInDays requires the {TessraClaims.SharesCreate} scope.");
        }

        var (secret, identifier) = ApiTokens.Generate();
        var now = DateTime.UtcNow;
        var token = new ApiToken
        {
            OwnerId = OwnerId(user),
            Name = name,
            Identifier = identifier,
            SecretHash = SecretTokens.Hash(secret),
            Scopes = string.Join(' ', scopes),
            CreatedAt = now,
            ExpiresAt = request.ExpiresInDays is { } days ? now.AddDays(days) : null,
            LinkExpiryDays = request.LinkExpiresInDays,
        };
        db.ApiTokens.Add(token);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tokens/{token.Id}",
            new CreatedToken(token.Id, token.Name, token.Identifier, scopes, token.CreatedAt, token.ExpiresAt, token.LinkExpiryDays, secret));
    }

    private static async Task<IResult> RevokeAsync(Guid id, ClaimsPrincipal user, TessraDbContext db, CancellationToken ct)
    {
        var ownerId = OwnerId(user);
        var now = DateTime.UtcNow;
        var updated = await db.ApiTokens
            .Where(t => t.Id == id && t.OwnerId == ownerId)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.RevokedAt, t => t.RevokedAt ?? now), ct);
        return updated == 0 ? ApiProblems.NotFound() : Results.NoContent();
    }
}
