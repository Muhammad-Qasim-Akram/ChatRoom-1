using ChatRoom.Api.Storage;

namespace ChatRoom.Tests;

// In-memory IFileStorage for tests. The browser "uploads" parts by calling PutPart
// (simulating the presigned PUT); everything else behaves like the real store.
public class FakeFileStorage : IFileStorage
{
    private readonly Dictionary<string, UploadState> _uploads = new();
    private readonly Dictionary<string, byte[]> _objects = new();

    // Test helpers: the last initiated key / upload id, and a way to push part bytes.
    public string? LastKey { get; private set; }
    public string? LastUploadId { get; private set; }
    public string? LastPresignKey { get; private set; }
    public bool FailDeletes { get; set; }
    public bool FailReads { get; set; }
    public int OpenReadCalls { get; private set; }
    public IReadOnlyList<int> LastPresignedPartNumbers { get; private set; } = Array.Empty<int>();

    public bool HasObject(string key) => _objects.ContainsKey(key);
    public bool HasUpload(string key) => _uploads.ContainsKey(key);

    private class UploadState
    {
        public readonly Dictionary<int, byte[]> Parts = new();
        public bool Completed;
    }

    public void PutPart(string key, int partNumber, byte[] data)
    {
        if (!_uploads.TryGetValue(key, out var st)) throw new InvalidOperationException("no such upload");
        st.Parts[partNumber] = data;
    }

    // Test helper: place a complete object directly (e.g. a pre-existing verified file).
    public void PutObject(string key, byte[] data) => _objects[key] = data;

    public Task<InitiatedUpload> InitiateAsync(string key, string contentType, int partCount, CancellationToken ct)
    {
        LastKey = key;
        LastUploadId = "up_" + key;
        _uploads[key] = new UploadState();
        var parts = Enumerable.Range(1, partCount)
            .Select(i => new PresignedPartUrl(i, $"fake://{key}/{i}"))
            .ToList();
        return Task.FromResult(new InitiatedUpload(LastUploadId, parts));
    }

    public Task<IReadOnlyList<CompletedPart>> ListPartsAsync(string key, string uploadId, CancellationToken ct)
    {
        IReadOnlyList<CompletedPart> r = _uploads[key].Parts
            .OrderBy(p => p.Key)
            .Select(p => new CompletedPart(p.Key, "etag" + p.Key))
            .ToList();
        return Task.FromResult(r);
    }

    public Task<IReadOnlyList<PresignedPartUrl>> PresignPartsAsync(
        string key, string uploadId, IReadOnlyList<int> partNumbers, CancellationToken ct)
    {
        LastPresignedPartNumbers = partNumbers.ToArray();
        IReadOnlyList<PresignedPartUrl> urls = partNumbers
            .Select(number => new PresignedPartUrl(number, $"fake://{key}/{number}"))
            .ToList();
        return Task.FromResult(urls);
    }

    public Task CompleteAsync(string key, string uploadId, IReadOnlyList<CompletedPart> parts, CancellationToken ct)
    {
        var st = _uploads[key];
        using var ms = new MemoryStream();
        foreach (var p in st.Parts.OrderBy(p => p.Key)) ms.Write(p.Value, 0, p.Value.Length);
        _objects[key] = ms.ToArray();
        st.Completed = true;
        return Task.CompletedTask;
    }

    public Task AbortAsync(string key, string uploadId, CancellationToken ct)
    {
        _uploads.Remove(key);
        _objects.Remove(key);
        return Task.CompletedTask;
    }

    public Task<PresignedDownload> PresignDownloadAsync(string key, string downloadName, CancellationToken ct)
    {
        LastPresignKey = key;
        return Task.FromResult(new PresignedDownload($"fake://dl/{key}", 300));
    }

    public Task<PresignedDownload> PresignInlineAsync(string key, string contentType, CancellationToken ct)
    {
        LastPresignKey = key;
        return Task.FromResult(new PresignedDownload($"fake://inline/{key}", 300));
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        if (FailDeletes) throw new IOException("Simulated storage delete failure");
        _objects.Remove(key);
        _uploads.Remove(key);
        return Task.CompletedTask;
    }

    public Task<StorageObjectRef> OpenReadAsync(string key, CancellationToken ct)
    {
        OpenReadCalls++;
        if (FailReads) throw new IOException("Simulated storage read failure");
        var data = _objects[key];
        return Task.FromResult(new StorageObjectRef(new MemoryStream(data), data.Length));
    }

    public Task<byte[]> ReadRangeAsync(string key, long offset, int length, CancellationToken ct)
    {
        var data = _objects[key];
        var buf = new byte[length];
        Array.Copy(data, (int)offset, buf, 0, length);
        return Task.FromResult(buf);
    }

    public Task PutObjectAsync(string key, byte[] data, string contentType, CancellationToken ct)
    {
        _objects[key] = data;
        return Task.CompletedTask;
    }
}