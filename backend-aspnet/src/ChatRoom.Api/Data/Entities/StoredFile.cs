namespace ChatRoom.Api.Data.Entities;

// One physical object in the bucket. Dedup is global: many messages (across rooms)
// can point at the same stored_files row; ref_count tracks how many attachments use it.
// Only rows with status == "verified" are eligible as dedup targets.
public class StoredFile
{
    public long Id { get; set; }                 // "id"
    public string Sha256 { get; set; } = "";     // "sha256" (hex, 64 chars)
    public long Size { get; set; }               // "size" (bytes)
    public string DetectedMime { get; set; } = ""; // "detected_mime" (from magic numbers)
    public string StorageKey { get; set; } = ""; // "storage_key" (object key in the bucket)
    public string Status { get; set; } = "pending"; // "status": pending | verified | rejected
    public int RefCount { get; set; }            // "ref_count" (attachments pointing here)
    public DateTime? ZeroSince { get; set; }     // "zero_since" (when ref_count last hit 0; null while >0)
    public DateTime CreatedAt { get; set; }      // "created_at"

    public ICollection<MessageAttachment> Attachments { get; set; } = new List<MessageAttachment>();
}

public static class StoredFileStatus
{
    public const string Pending = "pending";
    public const string Verified = "verified";
    public const string Rejected = "rejected";
}