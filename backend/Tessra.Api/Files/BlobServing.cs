using Microsoft.Net.Http.Headers;
using Tessra.Api.Data;
using Tessra.Api.Storage;

namespace Tessra.Api.Files;

/// <summary>
/// Streams file bytes with single-range support (works for providers without seekable streams)
/// and the safety headers required on the application origin (spec §7, Serving files).
/// </summary>
public static class BlobServing
{
    public const string RawContentSecurityPolicy = "sandbox";

    public static readonly TimeSpan PublicMaxAge = TimeSpan.FromMinutes(5);

    /// <param name="publicUntil">For a public share: serve with a shared-cache policy that never outlives this time (null means no expiry). Ignored when <paramref name="isPublic"/> is false.</param>
    public static async Task ServeAsync(HttpContext ctx, IStorageProvider storage, StoredFile file, bool isPublic, DateTime? publicUntil, ILogger logger, CancellationToken ct)
    {
        var response = ctx.Response;
        var (contentType, inline) = ContentTypes.ServingPolicy(file.MimeType);
        if (WantsDownload(ctx.Request))
        {
            inline = false;
        }
        var size = file.Blob.Size;
        var etag = new EntityTagHeaderValue("\"" + Convert.ToHexStringLower(file.Blob.Sha256.AsSpan(0, 16)) + "\"");

        var headers = response.Headers;
        headers.ContentSecurityPolicy = RawContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers["Cross-Origin-Resource-Policy"] = isPublic ? "cross-origin" : "same-origin";
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-Robots-Tag"] = "noindex, nofollow";
        headers.CacheControl = CacheControl(isPublic, publicUntil);
        headers.AcceptRanges = "bytes";
        headers.ETag = etag.ToString();
        headers.LastModified = new DateTimeOffset(DateTime.SpecifyKind(file.Blob.CreatedAt, DateTimeKind.Utc)).ToString("R");
        headers.ContentType = contentType;
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(file.DisplayName);
        headers.ContentDisposition = disposition.ToString();

        var ifNoneMatch = ctx.Request.GetTypedHeaders().IfNoneMatch;
        if (ifNoneMatch.Any(t => t.Compare(etag, useStrongComparison: false) || t.Equals(EntityTagHeaderValue.Any)))
        {
            response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        ReadRange? range = null;
        var unsatisfiable = false;
        if (size > 0 && TryGetRange(ctx.Request, etag, size, out var parsed, out unsatisfiable))
        {
            range = parsed;
        }
        else if (unsatisfiable)
        {
            response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            headers.ContentRange = $"bytes */{size}";
            return;
        }

        Stream? stream = null;
        if (!HttpMethods.IsHead(ctx.Request.Method) && size > 0)
        {
            try
            {
                stream = await storage.OpenReadAsync(file.Blob.ObjectKey, range, ct);
            }
            catch (StorageObjectNotFoundException)
            {
                logger.LogError("Stored object for file {FileId} (blob {BlobId}) is missing.", file.Id, file.BlobId);
                headers.Clear();
                response.StatusCode = StatusCodes.Status404NotFound;
                headers.CacheControl = "no-store";
                headers.XContentTypeOptions = "nosniff";
                return;
            }
        }

        await using (stream)
        {
            if (range is { } r)
            {
                response.StatusCode = StatusCodes.Status206PartialContent;
                headers.ContentRange = $"bytes {r.Offset}-{r.Offset + r.Length - 1}/{size}";
                response.ContentLength = r.Length;
            }
            else
            {
                response.StatusCode = StatusCodes.Status200OK;
                response.ContentLength = size;
            }

            if (stream is not null)
            {
                await stream.CopyToAsync(response.Body, ct);
            }
        }
    }

    public static bool WantsDownload(HttpRequest request) =>
        request.Query["download"].ToString() is "1" or "true";

    private static string CacheControl(bool isPublic, DateTime? publicUntil)
    {
        if (!isPublic)
        {
            return "private, no-store, no-transform";
        }
        var maxAge = PublicMaxAge;
        if (publicUntil is { } until && until - DateTime.UtcNow < maxAge)
        {
            maxAge = until - DateTime.UtcNow;
        }
        var seconds = (long)Math.Floor(maxAge.TotalSeconds);
        return seconds < 1 ? "no-store, no-transform" : $"public, max-age={seconds}, no-transform";
    }

    /// <summary>Single byte range only; multi-range requests are answered with the full body, as RFC 9110 allows.</summary>
    private static bool TryGetRange(HttpRequest request, EntityTagHeaderValue etag, long size, out ReadRange range, out bool unsatisfiable)
    {
        range = default;
        unsatisfiable = false;
        var headers = request.GetTypedHeaders();
        var rangeHeader = headers.Range;
        if (rangeHeader is null || !"bytes".Equals(rangeHeader.Unit.Value, StringComparison.OrdinalIgnoreCase) || rangeHeader.Ranges.Count != 1)
        {
            return false;
        }
        if (headers.IfRange is { } ifRange && (ifRange.EntityTag is null || !ifRange.EntityTag.Compare(etag, useStrongComparison: true)))
        {
            return false;
        }

        var item = rangeHeader.Ranges.Single();
        long start, end;
        if (item.From is null)
        {
            if (item.To is not > 0)
            {
                unsatisfiable = true;
                return false;
            }
            start = Math.Max(0, size - item.To.Value);
            end = size - 1;
        }
        else
        {
            start = item.From.Value;
            end = Math.Min(item.To ?? size - 1, size - 1);
            if (start >= size || end < start)
            {
                unsatisfiable = true;
                return false;
            }
        }
        range = new ReadRange(start, end - start + 1);
        return true;
    }
}
