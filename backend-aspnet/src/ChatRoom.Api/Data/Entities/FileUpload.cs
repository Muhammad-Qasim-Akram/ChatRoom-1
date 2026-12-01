namespace ChatRoom.Api.Data.Entities;

// An in-flight (or finished) multipart upload. Created by /init, closed by
// /complete or /abort. The cleanup service removes rows older than 24h.
// FileId is set once /complete creates the stored_files row.
public class FileUpload
{
    public long Id { get; set; }                 // "id" (the upload id returned to the client)
    public long UserId { get; set; }             // "user_id" (uploader; used for ownership checks)
    public long RoomId { get; set; }             // "room_id" (the room the file is destined for)
    public string StorageKey { get; set; } = ""; // "storage_key" (object key)
    public string? StorageUploadId { get; set; } // "storage_upload_id" (S3 multipart upload id)
    public string OriginalName { get; set; } = ""; // "original_name" (for blocklist + download name)
    public string? Sha256 { get; set; }          // "sha256" (null until Phase 2 hashing)
    public long Size { get; set; }               // "size" (bytes)
    public string DetectedMime { get; set; } = ""; // "detected_mime"
    public string Status { get; set; } = "pending"; // "status": pending | completed | aborted
    public long? FileId { get; set; }            // "file_id" (set at /complete)
    public DateTime CreatedAt { get; set; }      // "created_at"

    public User User { get; set; } = null!;      // navigation
    public Room Room { get; set; } = null!;      // navigation
}

public static class FileUploadStatus
{
    public const string Pending = "pending";
    public const string Completed = "completed";
    public const string Aborted = "aborted";
}