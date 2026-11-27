using System.Text;
using System.Text.Encodings.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tessra.Api.Configuration;
using Tessra.Api.Data;
using Tessra.Api.Files;
using Tessra.Api.Security;
using Tessra.Api.Storage;

namespace Tessra.Api.Sharing;

/// <summary>
/// Human share routes (outside /api, versioned independently): share page, raw bytes and the
/// per-upload deletion capability. Pages are server-rendered so link-preview crawlers see the
/// OpenGraph tags without running JavaScript.
/// </summary>
public static class ShareEndpoints
{
    private const string PageCsp = "default-src 'none'; img-src 'self'; media-src 'self'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static void MapShareEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/s/{token}", SharePageAsync);
        app.MapMethods("/s/{token}/raw", ["GET", "HEAD"], RawAsync);
        app.MapGet("/d/{token}", DeletePageAsync);
        app.MapPost("/d/{token}", DeleteAsync).DisableAntiforgery();
    }

    private static Task<StoredFile?> ResolveShareAsync(TessraDbContext db, string token, CancellationToken ct)
    {
        if (token.Length is < 20 or > 100)
        {
            return Task.FromResult<StoredFile?>(null);
        }
        var hash = SecretTokens.Hash(token);
        var now = DateTime.UtcNow;
        return db.Files
            .Include(f => f.Blob)
            .Where(f => f.State == FileState.Active &&
                f.Shares.Any(s => s.TokenHash == hash && s.RevokedAt == null && (s.ExpiresAt == null || s.ExpiresAt > now)))
            .SingleOrDefaultAsync(ct);
    }

    private static Task<StoredFile?> ResolveDeletionAsync(TessraDbContext db, string token, CancellationToken ct)
    {
        if (token.Length is < 20 or > 100)
        {
            return Task.FromResult<StoredFile?>(null);
        }
        var hash = SecretTokens.Hash(token);
        return db.Files.Include(f => f.Blob).Include(f => f.Shares)
            .SingleOrDefaultAsync(f => f.DeletionTokenHash == hash && f.State == FileState.Active, ct);
    }

    private static async Task<IResult> RawAsync(string token, HttpContext ctx, TessraDbContext db, IStorageProvider storage, bool? download, CancellationToken ct)
    {
        var file = await ResolveShareAsync(db, token, ct);
        if (file is null)
        {
            return NotFoundPage();
        }
        await BlobServing.ServeAsync(ctx, storage, file, publicCache: true, forceDownload: download == true, ct);
        return Results.Empty;
    }

    private static async Task<IResult> SharePageAsync(string token, TessraDbContext db, IOptions<TessraOptions> options, CancellationToken ct)
    {
        var file = await ResolveShareAsync(db, token, ct);
        if (file is null)
        {
            return NotFoundPage();
        }
        var o = options.Value;
        var raw = o.Url($"/s/{token}/raw");
        var rawPath = $"/s/{token}/raw"; // Relative in the page so CSP 'self' holds behind any host name.
        var name = Enc(file.DisplayName);
        var (_, inline) = ContentTypes.ServingPolicy(file.MimeType);

        var meta = new StringBuilder()
            .Append($"<meta property=\"og:title\" content=\"{name}\">")
            .Append($"<meta property=\"og:url\" content=\"{Enc(o.Url($"/s/{token}"))}\">")
            .Append("<meta property=\"og:site_name\" content=\"Tessra\">");
        string body;
        if (ContentTypes.IsImage(file.MimeType))
        {
            meta.Append($"<meta property=\"og:type\" content=\"website\"><meta property=\"og:image\" content=\"{Enc(raw)}\"><meta property=\"og:image:type\" content=\"{Enc(file.MimeType)}\"><meta name=\"twitter:card\" content=\"summary_large_image\"><meta name=\"twitter:image\" content=\"{Enc(raw)}\">");
            body = $"<img src=\"{Enc(rawPath)}\" alt=\"{name}\">";
        }
        else if (ContentTypes.IsVideo(file.MimeType))
        {
            meta.Append($"<meta property=\"og:type\" content=\"video.other\"><meta property=\"og:video\" content=\"{Enc(raw)}\"><meta property=\"og:video:type\" content=\"{Enc(file.MimeType)}\"><meta name=\"twitter:card\" content=\"summary\">");
            body = $"<video src=\"{Enc(rawPath)}\" controls preload=\"metadata\"></video>";
        }
        else if (ContentTypes.IsAudio(file.MimeType))
        {
            meta.Append("<meta property=\"og:type\" content=\"website\">");
            body = $"<audio src=\"{Enc(rawPath)}\" controls preload=\"metadata\"></audio>";
        }
        else
        {
            meta.Append("<meta property=\"og:type\" content=\"website\">");
            body = $"<p class=\"file\">{name}<br><span>{Enc(UploadEndpoints.FormatBytes(file.Size))}</span></p>";
        }

        var actions = $"<a href=\"{Enc(rawPath)}?download=1\">Download</a>" + (inline ? $" · <a href=\"{Enc(rawPath)}\">Open original</a>" : "");
        return Page(file.DisplayName, meta.ToString(), $"<main>{body}<nav>{actions}</nav></main>");
    }

    private static async Task<IResult> DeletePageAsync(string token, TessraDbContext db, CancellationToken ct)
    {
        var file = await ResolveDeletionAsync(db, token, ct);
        if (file is null)
        {
            return Page("Not found", "", "<main><h1>Nothing to delete</h1><p>This deletion link is invalid or the file was already deleted.</p></main>", StatusCodes.Status404NotFound);
        }
        return Page("Delete file", "",
            $"<main><h1>Delete “{Enc(file.DisplayName)}”?</h1><p>The file and all of its share links will stop working. Copies others already downloaded cannot be recalled.</p>" +
            "<form method=\"post\"><button type=\"submit\">Delete permanently</button></form></main>");
    }

    private static async Task<IResult> DeleteAsync(string token, TessraDbContext db, FileDeletionService deletion, CancellationToken ct)
    {
        var file = await ResolveDeletionAsync(db, token, ct);
        if (file is null)
        {
            return Page("Not found", "", "<main><h1>Nothing to delete</h1><p>This deletion link is invalid or the file was already deleted.</p></main>", StatusCodes.Status404NotFound);
        }
        await deletion.DeleteAsync(file, ct);
        return Page("Deleted", "", "<main><h1>File deleted</h1><p>Its links no longer work.</p></main>");
    }

    private static IResult NotFoundPage() =>
        Page("Not found", "", "<main><h1>Link not available</h1><p>This link is invalid, expired or was revoked.</p></main>", StatusCodes.Status404NotFound);

    private static string Enc(string value) => HtmlEncoder.Default.Encode(value);

    private static IResult Page(string title, string head, string body, int status = StatusCodes.Status200OK) =>
        new HtmlPageResult(status,
            "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            "<meta name=\"robots\" content=\"noindex\">" +
            $"<title>{Enc(title)}</title>{head}<style>{Styles}</style></head><body>{body}</body></html>");

    private const string Styles =
        ":root{color-scheme:light dark;--bg:#fafafa;--fg:#18181b;--muted:#71717a;--accent:#7c3aed}" +
        "@media (prefers-color-scheme:dark){:root{--bg:#09090b;--fg:#fafafa;--muted:#a1a1aa;--accent:#a78bfa}}" +
        "body{margin:0;min-height:100vh;display:grid;place-items:center;background:var(--bg);color:var(--fg);font:15px/1.5 system-ui,sans-serif}" +
        "main{max-width:min(100vw - 32px,1200px);padding:16px;text-align:center}" +
        "img,video{max-width:100%;max-height:80vh;border-radius:6px}audio{width:min(480px,100%)}" +
        "nav{margin-top:12px;color:var(--muted)}a{color:var(--accent)}.file span{color:var(--muted)}" +
        "h1{font-size:1.25rem}button{font:inherit;padding:8px 16px;border-radius:6px;border:0;background:#dc2626;color:#fff;cursor:pointer}";

    private sealed class HtmlPageResult(int status, string html) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.ContentSecurityPolicy = PageCsp;
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers.CacheControl = "no-store";
            return ctx.Response.WriteAsync(html, ctx.RequestAborted);
        }
    }
}
