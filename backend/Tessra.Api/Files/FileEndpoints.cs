using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tessra.Api.Common;
using Tessra.Api.Configuration;
using Tessra.Api.Data;
using Tessra.Api.Security;
using Tessra.Api.Storage;

namespace Tessra.Api.Files;

public static class FileEndpoints
{
    public static void MapFileEndpoints(this IEndpointRouteBuilder app)
    {
        var files = app.MapGroup("/api/v1/files").RequireAuthorization(AuthPolicies.FilesRead);
        files.MapGet("/", ListAsync);
        files.MapGet("/{id:guid}/content", ContentAsync);
        files.MapMethods("/{id:guid}/content", ["HEAD"], ContentAsync);
    }

    public sealed record FileListItem(Guid Id, string Name, string MimeType, long Size, DateTime CreatedAt, string ContentUrl, string? ShareUrl);

    /// <summary>Owner-scoped listing (spike: newest 100; cursor pagination arrives with A09).</summary>
    private static async Task<IResult> ListAsync(ClaimsPrincipal user, TessraDbContext db, IDataProtectionProvider dp, IOptions<TessraOptions> options, CancellationToken ct)
    {
        var ownerId = OwnerId(user);
        var now = DateTime.UtcNow;
        var rows = await db.Files
            .Where(f => f.OwnerId == ownerId && f.State == FileState.Active)
            .OrderByDescending(f => f.Id) // UUIDv7: time-ordered, unique tie-breaker included.
            .Take(100)
            .Select(f => new
            {
                f.Id,
                f.DisplayName,
                f.MimeType,
                f.Size,
                f.CreatedAt,
                Share = f.Shares
                    .Where(s => s.RevokedAt == null && (s.ExpiresAt == null || s.ExpiresAt > now))
                    .Select(s => s.ProtectedToken)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        var protector = dp.CreateProtector(UploadService.ShareTokenPurpose);
        var o = options.Value;
        return Results.Ok(rows.Select(r => new FileListItem(
            r.Id, r.DisplayName, r.MimeType, r.Size, r.CreatedAt,
            $"/api/v1/files/{r.Id}/content",
            r.Share is null ? null : o.Url($"/s/{protector.Unprotect(r.Share)}"))));
    }

    private static async Task<IResult> ContentAsync(Guid id, HttpContext ctx, TessraDbContext db, IStorageProvider storage, bool? download, CancellationToken ct)
    {
        var ownerId = OwnerId(ctx.User);
        var file = await db.Files.Include(f => f.Blob)
            .SingleOrDefaultAsync(f => f.Id == id && f.OwnerId == ownerId && f.State == FileState.Active, ct);
        if (file is null)
        {
            return ApiProblems.NotFound();
        }
        await BlobServing.ServeAsync(ctx, storage, file, publicCache: false, forceDownload: download == true, ct);
        return Results.Empty;
    }

    private static Guid OwnerId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

public static class AuthPolicies
{
    public const string Upload = "upload";
    public const string FilesRead = "files:read";
}

public static class AuthPolicyRegistration
{
    public static void AddTessraPolicies(this Microsoft.AspNetCore.Authorization.AuthorizationOptions o)
    {
        o.AddPolicy(AuthPolicies.Upload, p => p
            .RequireAuthenticatedUser()
            .RequireClaim(TessraClaims.Scope, TessraClaims.UploadCreate));
        o.AddPolicy(AuthPolicies.FilesRead, p => p
            .RequireAuthenticatedUser()
            .RequireClaim(TessraClaims.Scope, TessraClaims.FilesRead));
    }
}
