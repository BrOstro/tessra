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

    public static async Task ServeAsync(HttpContext ctx, IStorageProvider storage, StoredFile file, bool publicCache, bool forceDownload, CancellationToken ct)
    {
        var response = ctx.Response;
        var (contentType, inline) = ContentTypes.ServingPolicy(file.MimeType);
        if (forceDownload)
        {
            inline = false;
        }
        var size = file.Blob.Size;
        var etag = new EntityTagHeaderValue("\"" + Convert.ToHexStringLower(file.Blob.Sha256.AsSpan(0, 16)) + "\"");

        var headers = response.Headers;
        headers.ContentSecurityPolicy = RawContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers["Cross-Origin-Resource-Policy"] = publicCache ? "cross-origin" : "same-origin";
        headers["Referrer-Policy"] = "no-referrer";
        headers.CacheControl = publicCache ? "public, max-age=300" : "private, no-store";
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

        if (HttpMethods.IsHead(ctx.Request.Method) || response.ContentLength == 0)
        {
            return;
        }

        await using var stream = await storage.OpenReadAsync(file.Blob.ObjectKey, range, ct);
        await stream.CopyToAsync(response.Body, ct);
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
