using System.Buffers;
using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Tessra.Api.Configuration;

namespace Tessra.Api.Storage;

/// <summary>
/// S3-compatible provider. Streams of unknown length are uploaded with multipart upload using one
/// pooled part buffer, so memory per upload is bounded by <see cref="PartSize"/>.
/// </summary>
public sealed class S3StorageProvider : IStorageProvider, IDisposable
{
    /// <summary>S3 requires non-final parts of at least 5 MiB.</summary>
    public const int PartSize = 8 * 1024 * 1024;

    private readonly AmazonS3Client _s3;
    private readonly string _bucket;
    private readonly string _prefix;

    public S3StorageProvider(S3Options options)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = options.ServiceUrl,
            ForcePathStyle = options.ForcePathStyle,
            AuthenticationRegion = options.Region,
            // SDK v4 defaults to sending CRC checksums that several S3-compatible services reject.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        };
        _s3 = new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
        _bucket = options.Bucket;
        _prefix = options.Prefix.Trim('/') is { Length: > 0 } p ? p + "/" : "";
    }

    public string Id => "s3";

    public async Task<StoredObject> PutAsync(string key, Stream content, CancellationToken ct)
    {
        var objectKey = _prefix + key;
        var buffer = ArrayPool<byte>.Shared.Rent(PartSize);
        try
        {
            var filled = await FillAsync(content, buffer, ct);
            if (filled < PartSize)
            {
                using var body = new MemoryStream(buffer, 0, filled, writable: false);
                await _s3.PutObjectAsync(new PutObjectRequest
                {
                    BucketName = _bucket,
                    Key = objectKey,
                    InputStream = body,
                    AutoCloseStream = false,
                }, ct);
                return new StoredObject(key, filled);
            }

            var init = await _s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = _bucket, Key = objectKey }, ct);
            try
            {
                var parts = new List<PartETag>();
                long total = 0;
                var partNumber = 1;
                while (filled > 0)
                {
                    using var body = new MemoryStream(buffer, 0, filled, writable: false);
                    var part = await _s3.UploadPartAsync(new UploadPartRequest
                    {
                        BucketName = _bucket,
                        Key = objectKey,
                        UploadId = init.UploadId,
                        PartNumber = partNumber,
                        PartSize = filled,
                        InputStream = body,
                    }, ct);
                    parts.Add(new PartETag(partNumber, part.ETag));
                    total += filled;
                    partNumber++;
                    filled = await FillAsync(content, buffer, ct);
                }
                await _s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
                {
                    BucketName = _bucket,
                    Key = objectKey,
                    UploadId = init.UploadId,
                    PartETags = parts,
                }, ct);
                return new StoredObject(key, total);
            }
            catch
            {
                await TryAbortAsync(objectKey, init.UploadId);
                throw;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async Task<Stream> OpenReadAsync(string key, ReadRange? range, CancellationToken ct)
    {
        var request = new GetObjectRequest { BucketName = _bucket, Key = _prefix + key };
        if (range is { } r)
        {
            request.ByteRange = new ByteRange(r.Offset, r.Offset + r.Length - 1);
        }
        try
        {
            var response = await _s3.GetObjectAsync(request, ct);
            return new BoundedReadStream(response.ResponseStream, response.ContentLength, response);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            throw new StorageObjectNotFoundException(key);
        }
    }

    public async Task<ObjectMetadata> StatAsync(string key, CancellationToken ct)
    {
        try
        {
            var meta = await _s3.GetObjectMetadataAsync(_bucket, _prefix + key, ct);
            return new ObjectMetadata(meta.ContentLength);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            throw new StorageObjectNotFoundException(key);
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct) =>
        _s3.DeleteObjectAsync(_bucket, _prefix + key, ct);

    public void Dispose() => _s3.Dispose();

    private static async Task<int> FillAsync(Stream content, byte[] buffer, CancellationToken ct)
    {
        var filled = 0;
        while (filled < PartSize)
        {
            var n = await content.ReadAsync(buffer.AsMemory(filled, PartSize - filled), ct);
            if (n == 0)
            {
                break;
            }
            filled += n;
        }
        return filled;
    }

    private async Task TryAbortAsync(string objectKey, string uploadId)
    {
        try
        {
            await _s3.AbortMultipartUploadAsync(_bucket, objectKey, uploadId, CancellationToken.None);
        }
        catch (AmazonServiceException)
        {
            // Incomplete multipart uploads should also be expired by a bucket lifecycle rule.
        }
    }
}
