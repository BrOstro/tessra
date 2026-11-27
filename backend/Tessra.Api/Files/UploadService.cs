using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Tessra.Api.Configuration;
using Tessra.Api.Data;
using Tessra.Api.Security;
using Tessra.Api.Storage;

namespace Tessra.Api.Files;

public sealed class InsufficientStorageException() : Exception("Not enough free storage space for this upload.");

public enum UploadVisibility
{
    /// <summary>Only the owner can fetch it, through an authenticated URL.</summary>
    Private,
    /// <summary>Anyone with the unguessable share link can fetch it.</summary>
    Unlisted,
}

public sealed record UploadRequest(Guid OwnerId, string FileName, Stream Content, UploadVisibility Visibility);

public sealed record UploadResult(StoredFile File, string? ShareToken, string DeletionToken);

/// <summary>
/// Upload state machine (spec §7): capacity check -> stream to an immutable key while counting,
/// hashing and sniffing -> commit blob, file, share and outbox event in one transaction -> respond.
/// Objects whose metadata commit fails are deleted; crashes are left to orphan reconciliation.
/// </summary>
public sealed class UploadService(
    TessraDbContext db,
    IStorageProvider storage,
    IOptions<TessraOptions> options,
    IDataProtectionProvider dataProtection,
    ILogger<UploadService> logger)
{
    public const string ShareTokenPurpose = "Tessra.Shares.Token.v1";

    public async Task<UploadResult> UploadAsync(UploadRequest request, CancellationToken ct)
    {
        var limits = options.Value;
        if (storage is IStorageCapacity capacity && capacity.GetAvailableBytes() is { } available &&
            available - limits.MaxUploadBytes < limits.MinFreeDiskBytes)
        {
            throw new InsufficientStorageException();
        }

        var now = DateTime.UtcNow;
        var blobId = Guid.CreateVersion7();
        var key = $"blobs/{now:yyyy}/{now:MM}/{blobId:N}";

        StoredObject stored;
        using var metered = new MeteredReadStream(request.Content, limits.MaxUploadBytes);
        stored = await storage.PutAsync(key, metered, ct);

        try
        {
            var mime = ContentTypes.Detect(metered.Prefix, request.FileName);
            var deletionToken = SecretTokens.Generate();
            var blob = new Blob
            {
                Id = blobId,
                ProviderId = storage.Id,
                ObjectKey = key,
                Size = stored.Size,
                Sha256 = metered.GetSha256(),
            };
            var file = new StoredFile
            {
                OwnerId = request.OwnerId,
                BlobId = blob.Id,
                Blob = blob,
                DisplayName = request.FileName,
                OriginalName = request.FileName,
                MimeType = mime,
                Size = stored.Size,
                DeletionTokenHash = SecretTokens.Hash(deletionToken),
            };
            db.Blobs.Add(blob);
            db.Files.Add(file);

            string? shareToken = null;
            if (request.Visibility == UploadVisibility.Unlisted)
            {
                shareToken = SecretTokens.Generate();
                db.Shares.Add(new Share
                {
                    FileId = file.Id,
                    File = file,
                    TokenHash = SecretTokens.Hash(shareToken),
                    ProtectedToken = dataProtection.CreateProtector(ShareTokenPurpose).Protect(shareToken),
                });
            }

            db.OutboxEvents.Add(new OutboxEvent
            {
                Type = "file.uploaded",
                Payload = JsonSerializer.Serialize(new { fileId = file.Id, ownerId = file.OwnerId }),
            });

            // Not cancellable: once bytes are stored, finishing the commit is cheaper than cleanup.
            await db.SaveChangesAsync(CancellationToken.None);
            return new UploadResult(file, shareToken, deletionToken);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Metadata commit failed for uploaded object; deleting it");
            await storage.DeleteAsync(key, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Strips path components and control characters from a client-supplied name.</summary>
    public static string SanitizeFileName(string? name)
    {
        var baseName = (name ?? "").Replace('\\', '/');
        baseName = baseName[(baseName.LastIndexOf('/') + 1)..];
        baseName = new string([.. baseName.Where(c => !char.IsControl(c))]).Trim().Trim('.');
        if (baseName.Length > 255)
        {
            var ext = Path.GetExtension(baseName);
            baseName = string.Concat(baseName.AsSpan(0, 255 - Math.Min(ext.Length, 32)), ext.Length <= 32 ? ext : "");
        }
        return baseName.Length == 0 ? "upload" : baseName;
    }
}
