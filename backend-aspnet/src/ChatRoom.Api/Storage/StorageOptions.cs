namespace ChatRoom.Api.Storage;

// Strongly-typed config for file storage. Values come from user-secrets / env
// (section "Storage"), never from code. Example env vars:
//   Storage__ServiceUrl=http://localhost:9000
//   Storage__AccessKey=minioadmin
//   Storage__SecretKey=minioadmin
//   Storage__Bucket=chatroom
public class StorageOptions
{
    public string ServiceUrl { get; set; } = "";
    // Alias some S3 providers (Backblaze B2) call it "Endpoint"; either is accepted.
    public string Endpoint { get; set; } = "";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string Bucket { get; set; } = "chatroom";
    public string Region { get; set; } = "us-east-1";

    // Optional prefix prepended to every object key (e.g. "smoke-123/"). Empty in
    // production; the smoke test sets it so all test objects share one deletable prefix.
    public string KeyPrefix { get; set; } = "";

    public int PartSizeBytes { get; set; } = 8 * 1024 * 1024; // 8 MB per part
    public int DownloadTtlSeconds { get; set; } = 300;         // presigned download lives 5 min

    public LimitsOptions Limits { get; set; } = new();

    public class LimitsOptions
    {
        public long MaxFileSize { get; set; } = 100L * 1024 * 1024;   // 100 MB
        public int MaxFilesPerMessage { get; set; } = 10;
        public long PerUserQuota { get; set; } = 2L * 1024 * 1024 * 1024; // 2 GB
        public int InitRatePerMinute { get; set; } = 30;               // /init rate limit

        // Files smaller than this skip client-side hashing (Phase 2) and are never dedup targets.
        public long MinHashSkipBytes { get; set; } = 512 * 1024;
    }
}