namespace ChatRoom.Api.Dtos;

// ---- request DTOs ----

public class InitFileRequest
{
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Mime { get; set; } = "";
    public long RoomId { get; set; }
    public string? Sha256 { get; set; } // Phase 2 (optional in Phase 1)
}

public class CompleteFileRequest
{
    public List<PartDto> Parts { get; set; } = new();
}

public class PartDto
{
    public int PartNumber { get; set; }
    public string ETag { get; set; } = "";
}

// ---- response DTOs ----

public class PresignedPartDto
{
    public int PartNumber { get; set; }
    public string Url { get; set; } = "";
}

public class InitFileResponse
{
    public long UploadId { get; set; }
    public int PartSize { get; set; }
    public List<PresignedPartDto> Parts { get; set; } = new();
}

public class PartsResponse
{
    public List<PartDto> Parts { get; set; } = new();
}

public class CompleteFileResponse
{
    public long FileId { get; set; }
    public string Status { get; set; } = "pending"; // stored_files status after magic check
    public string Mime { get; set; } = "";
}

public class DownloadResponse
{
    public string Url { get; set; } = "";
    public int ExpiresIn { get; set; }
}

// The shape embedded in the chat_message WebSocket frame (additive; never the hash/key).
public class AttachmentDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Mime { get; set; } = "";
    public string Kind { get; set; } = "file";
}