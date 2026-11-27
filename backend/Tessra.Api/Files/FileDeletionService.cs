using System.Text.Json;
using Tessra.Api.Data;
using Tessra.Api.Storage;

namespace Tessra.Api.Files;

/// <summary>
/// Deletes a file: revokes its shares and marks it deleted in one transaction, then removes the
/// object. A failed object delete leaves the blob PendingDelete for reconciliation; links are
/// already dead because serving checks file and share state.
/// </summary>
public sealed class FileDeletionService(TessraDbContext db, IStorageProvider storage, ILogger<FileDeletionService> logger)
{
    public async Task DeleteAsync(StoredFile file, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        file.State = FileState.Deleted;
        file.DeletedAt = now;
        file.Revision++;
        foreach (var share in file.Shares.Where(s => s.RevokedAt is null))
        {
            share.RevokedAt = now;
        }
        file.Blob.State = BlobState.PendingDelete;
        db.OutboxEvents.Add(new OutboxEvent
        {
            Type = "file.deleted",
            Payload = JsonSerializer.Serialize(new { fileId = file.Id, ownerId = file.OwnerId }),
        });
        await db.SaveChangesAsync(ct);

        try
        {
            await storage.DeleteAsync(file.Blob.ObjectKey, CancellationToken.None);
            file.Blob.State = BlobState.Deleted;
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Object delete failed for blob {BlobId}; left for reconciliation", file.Blob.Id);
        }
    }
}
