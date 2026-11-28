using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tessra.Api.Common;
using Tessra.Api.Configuration;
using Tessra.Api.Data;
using Tessra.Api.Files;
using Tessra.Api.Security;

namespace Tessra.Api.Sharing;

/// <summary>Owner-side share management. A share always resolves the logical file, so renames keep its URL.</summary>
public static class ShareApiEndpoints
{
    public sealed record ShareItem(Guid Id, string Url, string RawUrl, DateTime CreatedAt, DateTime? ExpiresAt, DateTime? RevokedAt, bool Active);

    public sealed record CreateShareRequest(DateTime? ExpiresAt);

    public static void MapShareApiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/files/{id:guid}/shares", ListAsync).RequireAuthorization(AuthPolicies.FilesRead);
        app.MapPost("/api/v1/files/{id:guid}/shares", CreateAsync).RequireAuthorization(AuthPolicies.SharesCreate).DisableAntiforgery();
        app.MapDelete("/api/v1/shares/{id:guid}", RevokeAsync).RequireAuthorization(AuthPolicies.SharesCreate).DisableAntiforgery();
    }

    public static ShareItem Item(Share share, ShareIssuer shares, TessraOptions options)
    {
        var token = shares.Unprotect(share);
        return new ShareItem(
            share.Id,
            options.Url($"/s/{token}"),
            options.Url($"/s/{token}/raw"),
            share.CreatedAt,
            share.ExpiresAt,
            share.RevokedAt,
            share.RevokedAt is null && (share.ExpiresAt is null || share.ExpiresAt > DateTime.UtcNow));
    }

    private static async Task<IResult> ListAsync(Guid id, ClaimsPrincipal user, TessraDbContext db, ShareIssuer shares, IOptions<TessraOptions> options, CancellationToken ct)
    {
        var file = await FileEndpoints.FindAsync(db, id, FileEndpoints.OwnerId(user), ct);
        return file is null
            ? ApiProblems.NotFound()
            : Results.Ok(file.Shares.OrderBy(s => s.Id).Select(s => Item(s, shares, options.Value)));
    }

    private static async Task<IResult> CreateAsync(Guid id, CreateShareRequest? body, ClaimsPrincipal user, TessraDbContext db, ShareIssuer shares, IOptions<TessraOptions> options, CancellationToken ct)
    {
        DateTime? expiresAt = body?.ExpiresAt is { } requested
            ? (requested.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(requested, DateTimeKind.Utc) : requested.ToUniversalTime())
            : null;
        if (expiresAt <= DateTime.UtcNow)
        {
            return ApiProblems.Result(StatusCodes.Status400BadRequest, "expiry_in_past", "The expiry time must be in the future.");
        }
        var file = await FileEndpoints.FindAsync(db, id, FileEndpoints.OwnerId(user), ct);
        if (file is null)
        {
            return ApiProblems.NotFound();
        }
        var (share, _) = shares.Add(db, file, expiresAt);
        await db.SaveChangesAsync(ct);
        return Results.Json(Item(share, shares, options.Value), statusCode: StatusCodes.Status201Created);
    }

    /// <summary>Idempotent. Copies already fetched or held in public caches cannot be recalled.</summary>
    private static async Task<IResult> RevokeAsync(Guid id, ClaimsPrincipal user, TessraDbContext db, CancellationToken ct)
    {
        var ownerId = FileEndpoints.OwnerId(user);
        var share = await db.Shares.SingleOrDefaultAsync(s => s.Id == id && s.File.OwnerId == ownerId && s.File.State == FileState.Active, ct);
        if (share is null)
        {
            return ApiProblems.NotFound();
        }
        share.RevokedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
