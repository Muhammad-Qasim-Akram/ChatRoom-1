using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace ChatRoom.Api.Storage;

// S3-compatible implementation (AWS S3 / Cloudflare R2 / MinIO).
// The browser talks to storage directly via presigned URLs; the API only mints them.
public class S3FileStorage : IFileStorage
{
    private readonly IAmazonS3 _s3;
    private readonly StorageOptions _opt;
    private readonly ILogger<S3FileStorage> _logger;
    private readonly SemaphoreSlim _bucketLock = new(1, 1);
    private bool _bucketEnsured;

    public S3FileStorage(IOptions<StorageOptions> options, ILogger<S3FileStorage> logger)
    {
        _opt = options.Value;
        _logger = logger;

        // Path-style addressing is required by MinIO (bucket in the path, not the host).
        var endpoint = !string.IsNullOrWhiteSpace(_opt.ServiceUrl) ? _opt.ServiceUrl : _opt.Endpoint;
        // Sign with the configured region (B2 "us-east-005", R2 "auto", etc.) without
        // overriding ServiceURL. RegionEndpoint would replace the host, so we do not set it.
        var regionName = _opt.Region.StartsWith("s3.", StringComparison.Ordinal) ? _opt.Region[3..] : _opt.Region;
        var config = new AmazonS3Config
        {
            ServiceURL = endpoint,
            ForcePathStyle = true,
            AuthenticationRegion = regionName,
        };
        _s3 = new AmazonS3Client(_opt.AccessKey, _opt.SecretKey, config);
    }

    // Prepend the configured key prefix (empty in production) so every object lives
    // under one namespace; the smoke test uses this to delete all its objects at the end.
    private string K(string key) => _opt.KeyPrefix + key;

    // Create the bucket on first use so local dev (fresh MinIO) just works.
    // For S3-compatible providers (B2) the bucket already exists and HeadBucket/
    // GetBucketLocation may be unsupported, so any failure here is non-fatal.
    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        if (_bucketEnsured) return;
        await _bucketLock.WaitAsync(ct);
        try
        {
            if (_bucketEnsured) return;
            try
            {
                await _s3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = _opt.Bucket }, ct);
            }
            catch (AmazonS3Exception e) when (e.ErrorCode == "NoSuchBucket")
            {
                await _s3.PutBucketAsync(new PutBucketRequest { BucketName = _opt.Bucket, UseClientRegion = true }, ct);
            }
            catch (AmazonS3Exception e) when (
                e.ErrorCode is "NotImplemented" or "MethodNotAllowed" or "AccessDenied" or "NoSuchKey")
            {
                StorageErrorLog.Log(
                    _logger,
                    _opt.Bucket,
                    "GetBucketLocation probe (continuing with configured storage)",
                    e,
                    LogLevel.Warning);
            }
            _bucketEnsured = true;
        }
        finally { _bucketLock.Release(); }
    }

    public async Task<InitiatedUpload> InitiateAsync(string key, string contentType, int partCount, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);

        InitiateMultipartUploadResponse create;
        try
        {
            create = await _s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = _opt.Bucket,
                Key = K(key),
                ContentType = contentType,
            }, ct);
        }
        catch (AmazonS3Exception e)
        {
            StorageErrorLog.Log(_logger, _opt.Bucket, "InitiateMultipartUpload", e);
            throw;
        }

        var partNumbers = Enumerable.Range(1, partCount).ToArray();
        return new InitiatedUpload(create.UploadId, CreatePartUrls(key, create.UploadId, partNumbers));
    }

    public async Task<IReadOnlyList<CompletedPart>> ListPartsAsync(string key, string uploadId, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        var resp = await _s3.ListPartsAsync(new ListPartsRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            UploadId = uploadId,
        }, ct);

        return resp.Parts
            .OrderBy(p => p.PartNumber)
            .Select(p => new CompletedPart(p.PartNumber, p.ETag))
            .ToList();
    }

    public async Task<IReadOnlyList<PresignedPartUrl>> PresignPartsAsync(
        string key, string uploadId, IReadOnlyList<int> partNumbers, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        return CreatePartUrls(key, uploadId, partNumbers);
    }

    private IReadOnlyList<PresignedPartUrl> CreatePartUrls(
        string key, string uploadId, IReadOnlyList<int> partNumbers)
    {
        return partNumbers.Select(partNumber =>
        {
            var req = new GetPreSignedUrlRequest
            {
                BucketName = _opt.Bucket,
                Key = K(key),
                Verb = HttpVerb.PUT,
                Expires = DateTime.UtcNow.AddHours(24),
                PartNumber = partNumber,
                UploadId = uploadId,
            };
            return new PresignedPartUrl(partNumber, _s3.GetPreSignedURL(req));
        }).ToList();
    }

    public async Task CompleteAsync(string key, string uploadId, IReadOnlyList<CompletedPart> parts, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        await _s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            UploadId = uploadId,
            PartETags = parts.Select(p => new PartETag(p.PartNumber, p.ETag)).ToList(),
        }, ct);
    }

    public async Task AbortAsync(string key, string uploadId, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        await _s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            UploadId = uploadId,
        }, ct);
    }

    public async Task<PresignedDownload> PresignDownloadAsync(string key, string downloadName, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);

        // Force a download (not inline render) and a generic binary content type.
        // NOTE: a presigned URL cannot emit X-Content-Type-Options: nosniff (S3 does not
        // return arbitrary headers); attachment + octet-stream is the practical equivalent.
        var safeName = downloadName.Replace("\"", "_");
        var req = new GetPreSignedUrlRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.AddSeconds(_opt.DownloadTtlSeconds),
            ResponseHeaderOverrides = new ResponseHeaderOverrides
            {
                ContentDisposition = $"attachment; filename=\"{safeName}\"",
                ContentType = "application/octet-stream",
            },
        };

        return new PresignedDownload(_s3.GetPreSignedURL(req), _opt.DownloadTtlSeconds);
    }

    public async Task<PresignedDownload> PresignInlineAsync(string key, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        var req = new GetPreSignedUrlRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.AddSeconds(_opt.DownloadTtlSeconds),
            ResponseHeaderOverrides = new ResponseHeaderOverrides
            {
                ContentDisposition = "inline",
                ContentType = contentType,
            },
        };

        return new PresignedDownload(_s3.GetPreSignedURL(req), _opt.DownloadTtlSeconds);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        await _s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = _opt.Bucket, Key = K(key) }, ct);
    }

    public async Task<StorageObjectRef> OpenReadAsync(string key, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        // S3-compatible stores (B2) can briefly 404 a just-completed multipart object;
        // retry a few times before giving up.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var resp = await _s3.GetObjectAsync(new GetObjectRequest { BucketName = _opt.Bucket, Key = K(key) }, ct);
                return new StorageObjectRef(resp.ResponseStream, resp.ContentLength);
            }
            catch (AmazonS3Exception e) when (e.ErrorCode == "NoSuchKey" && attempt < 5)
            {
                await Task.Delay(300 * attempt, ct);
            }
        }
    }

    public async Task<byte[]> ReadRangeAsync(string key, long offset, int length, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        // S3 ranged GET via ByteRange (start..end inclusive).
        var resp = await _s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            ByteRange = new ByteRange(offset, offset + length - 1),
        }, ct);

        using var ms = new MemoryStream();
        await resp.ResponseStream.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    public async Task PutObjectAsync(string key, byte[] data, string contentType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        using var ms = new MemoryStream(data);
        await _s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _opt.Bucket,
            Key = K(key),
            ContentType = contentType,
            UseChunkEncoding = false,
            InputStream = ms,
        }, ct);
    }
}