namespace ChatRoom.Api.Storage;

// Abstraction over the object store so the rest of the app never depends on AWS
// directly (swappable / fakeable in tests, like IRoomConnectionManager).
public interface IFileStorage
{
    // Start a multipart upload; returns one presigned PUT url per part.
    Task<InitiatedUpload> InitiateAsync(string key, string contentType, int partCount, CancellationToken ct);

    // Which parts already arrived (used to resume after a refresh).
    Task<IReadOnlyList<CompletedPart>> ListPartsAsync(string key, string uploadId, CancellationToken ct);

    // Mint fresh PUT urls for only the parts that have not arrived yet.
    Task<IReadOnlyList<PresignedPartUrl>> PresignPartsAsync(
        string key, string uploadId, IReadOnlyList<int> partNumbers, CancellationToken ct);

    // Finish the multipart upload from the client-provided part list.
    Task CompleteAsync(string key, string uploadId, IReadOnlyList<CompletedPart> parts, CancellationToken ct);

    // Cancel and clean up an in-flight multipart upload.
    Task AbortAsync(string key, string uploadId, CancellationToken ct);

    // Presigned GET url (short lived) that forces a download.
    Task<PresignedDownload> PresignDownloadAsync(string key, string downloadName, CancellationToken ct);

    // Presigned GET url that renders a known-safe image inline.
    Task<PresignedDownload> PresignInlineAsync(string key, string contentType, CancellationToken ct);

    // Permanently remove the object.
    Task DeleteAsync(string key, CancellationToken ct);

    // Server-side read (for hashing / thumbnails). Caller disposes the stream.
    Task<StorageObjectRef> OpenReadAsync(string key, CancellationToken ct);

    // Read a specific byte range (for the dedup possession check). Works on real S3
    // (ranged GetObject) and on the in-memory fake.
    Task<byte[]> ReadRangeAsync(string key, long offset, int length, CancellationToken ct);

    // Write a complete object (used for server-generated thumbnails).
    Task PutObjectAsync(string key, byte[] data, string contentType, CancellationToken ct);
}

// One presigned URL for a single part.
public sealed record PresignedPartUrl(int PartNumber, string Url);

// A part the client finished uploading.
public sealed record CompletedPart(int PartNumber, string ETag);

public sealed record InitiatedUpload(string UploadId, IReadOnlyList<PresignedPartUrl> Parts);

public sealed record PresignedDownload(string Url, int ExpiresInSeconds);

// A readable object plus its length; dispose the Stream when done.
public sealed record StorageObjectRef(Stream Stream, long Length) : IDisposable
{
    public void Dispose() => Stream.Dispose();
}