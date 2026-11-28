using System.Text.Json;
using Tessra.Api.Data;

namespace Tessra.Api.Files;

/// <summary>
/// Deletes a file: revokes its shares, marks it deleted and marks its blob PendingDelete in one
/// transaction, then tries the object delete. If that fails the reconciler retries it; links are
/// already dead because serving checks file and share state.
/// </summary>
public sealed class FileDeletionService(TessraDbContext db, StorageReconciler reconciler)
{
    /// <param name="file">Loaded with its blob and shares.</param>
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

        await reconciler.TryPurgeAsync(file.BlobId, CancellationToken.None);
    }
}
