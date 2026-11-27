namespace Tessra.Api.Storage;

/// <summary>
/// Filesystem provider. Objects are written to a staging file, flushed to disk and atomically
/// moved into place, so a key either holds a complete object or nothing.
/// </summary>
public sealed class LocalStorageProvider : IStorageProvider, IStorageCapacity
{
    private const int BufferSize = 81920;
    private readonly string _root;
    private readonly string _staging;

    public LocalStorageProvider(string root)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        _staging = Path.Combine(_root, ".staging");
        Directory.CreateDirectory(_staging);
    }

    public string Id => "local";

    public async Task<StoredObject> PutAsync(string key, Stream content, CancellationToken ct)
    {
        var final = Resolve(key);
        if (File.Exists(final))
        {
            throw new IOException($"Storage object '{key}' already exists; keys are immutable.");
        }

        var staging = Path.Combine(_staging, Guid.NewGuid().ToString("N"));
        try
        {
            long size;
            await using (var fs = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous))
            {
                await content.CopyToAsync(fs, BufferSize, ct);
                fs.Flush(flushToDisk: true);
                size = fs.Length;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            File.Move(staging, final, overwrite: false);
            return new StoredObject(key, size);
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    public Task<Stream> OpenReadAsync(string key, ReadRange? range, CancellationToken ct)
    {
        var path = Resolve(key);
        FileStream fs;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new StorageObjectNotFoundException(key);
        }

        if (range is not { } r)
        {
            return Task.FromResult<Stream>(fs);
        }
        fs.Seek(r.Offset, SeekOrigin.Begin);
        return Task.FromResult<Stream>(new BoundedReadStream(fs, r.Length));
    }

    public Task<ObjectMetadata> StatAsync(string key, CancellationToken ct)
    {
        var info = new FileInfo(Resolve(key));
        return info.Exists
            ? Task.FromResult(new ObjectMetadata(info.Length))
            : throw new StorageObjectNotFoundException(key);
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        File.Delete(Resolve(key)); // No-op when missing.
        return Task.CompletedTask;
    }

    public long? GetAvailableBytes() => new DriveInfo(_root).AvailableFreeSpace;

    /// <summary>Maps a generated key to a path, rejecting anything that could escape the root.</summary>
    private string Resolve(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Contains('\\') || key.Contains('\0') || key.StartsWith('/') ||
            key.Split('/').Any(segment => segment is "" or "." or ".." || segment.StartsWith('.')))
        {
            throw new ArgumentException("Invalid storage key.", nameof(key));
        }
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root, StringComparison.Ordinal))
        {
            throw new ArgumentException("Storage key escapes the storage root.", nameof(key));
        }
        return full;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Left for orphan reconciliation.
        }
    }
}
