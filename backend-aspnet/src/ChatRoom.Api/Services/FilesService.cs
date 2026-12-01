using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Files;
using ChatRoom.Api.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatRoom.Api.Services;

public interface IFileService
{
    Task<InitFileResponse> InitAsync(long userId, InitFileRequest req, CancellationToken ct);
    Task<PartsResponse> GetPartsAsync(long userId, long uploadId, CancellationToken ct);
    Task<CompleteFileResponse> CompleteAsync(long userId, long uploadId, CompleteFileRequest req, CancellationToken ct);
    Task AbortAsync(long userId, long uploadId, CancellationToken ct);
    Task<DownloadResponse> DownloadAsync(long userId, long attachmentId, CancellationToken ct);
}

// All membership checks go through IRoomAccessService (condition 5) — never re-implemented here.
public class FilesService : IFileService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IFileStorage _storage;
    private readonly StorageOptions _opt;

    public FilesService(AppDbContext db, IRoomAccessService access, IFileStorage storage, IOptions<StorageOptions> opt)
    {
        _db = db;
        _access = access;
        _storage = storage;
        _opt = opt.Value;
    }

    public async Task<InitFileResponse> InitAsync(long userId, InitFileRequest req, CancellationToken ct)
    {
        var limits = _opt.Limits;

        if (req.Size <= 0)
            throw new ValidationException(new Dictionary<string, string[]> { ["size"] = new[] { "Invalid size." } });
        if (req.Size > limits.MaxFileSize)
            throw new ApiErrorException(StatusCodes.Status400BadRequest, "file too large");

        // Room must exist and be visible to the caller (404 for private/direct non-members).
        if (!await _access.CanAccessAsync(userId, req.RoomId, ct))
            throw new ApiErrorException(StatusCodes.Status404NotFound, "room not found");

        // Simple per-user rate limit on /init (count uploads in the last minute).
        var recent = await _db.FileUploads.CountAsync(
            u => u.UserId == userId && u.CreatedAt >= DateTime.UtcNow.AddMinutes(-1), ct);
        if (recent >= limits.InitRatePerMinute)
            throw new ApiErrorException(StatusCodes.Status429TooManyRequests, "too many uploads, slow down");

        // Per-user quota = sum of sizes of the user's non-aborted uploads.
        var used = await _db.FileUploads
            .Where(u => u.UserId == userId && u.Status != FileUploadStatus.Aborted)
            .SumAsync(u => (long?)u.Size, ct) ?? 0;
        if (used + req.Size > limits.PerUserQuota)
            throw new ApiErrorException(StatusCodes.Status400BadRequest, "storage quota exceeded");

        var partSize = _opt.PartSizeBytes;
        var partCount = (int)Math.Max(1, (req.Size + partSize - 1) / partSize);
        var key = Guid.NewGuid().ToString("N"); // opaque object key; never exposed to clients

        var upload = new FileUpload
        {
            UserId = userId,
            RoomId = req.RoomId,
            StorageKey = key,
            OriginalName = req.Name ?? "",
            Size = req.Size,
            DetectedMime = req.Mime ?? "",
            Status = FileUploadStatus.Pending,
            CreatedAt = DateTime.UtcNow,
        };
        _db.FileUploads.Add(upload);
        await _db.SaveChangesAsync(ct);

        var init = await _storage.InitiateAsync(key, req.Mime ?? "application/octet-stream", partCount, ct);
        upload.StorageUploadId = init.UploadId;
        await _db.SaveChangesAsync(ct);

        return new InitFileResponse
        {
            UploadId = upload.Id,
            PartSize = partSize,
            Parts = init.Parts.Select(p => new PresignedPartDto { PartNumber = p.PartNumber, Url = p.Url }).ToList(),
        };
    }

    public async Task<PartsResponse> GetPartsAsync(long userId, long uploadId, CancellationToken ct)
    {
        var upload = await _db.FileUploads.FirstOrDefaultAsync(u => u.Id == uploadId && u.UserId == userId, ct)
            ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "upload not found");

        var parts = await _storage.ListPartsAsync(upload.StorageKey, upload.StorageUploadId!, ct);
        return new PartsResponse
        {
            Parts = parts.Select(p => new PartDto { PartNumber = p.PartNumber, ETag = p.ETag }).ToList(),
        };
    }

    public async Task<CompleteFileResponse> CompleteAsync(long userId, long uploadId, CompleteFileRequest req, CancellationToken ct)
    {
        var upload = await _db.FileUploads.FirstOrDefaultAsync(u => u.Id == uploadId && u.UserId == userId, ct)
            ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "upload not found");
        if (upload.Status != FileUploadStatus.Pending)
            throw new ApiErrorException(StatusCodes.Status400BadRequest, "upload is not pending");

        await _storage.CompleteAsync(upload.StorageKey, upload.StorageUploadId!,
            req.Parts.Select(p => new CompletedPart(p.PartNumber, p.ETag)).ToList(), ct);

        // Magic-number check on the real bytes now that they exist in storage (condition 1).
        var (detected, length) = await ReadHeaderAsync(upload.StorageKey, ct);

        if (MagicNumbers.IsBlocked(detected, upload.OriginalName) ||
            MagicNumbers.IsImageMismatch(upload.DetectedMime, detected))
        {
            await _storage.DeleteAsync(upload.StorageKey, ct); // remove the bad object
            upload.Status = FileUploadStatus.Aborted;
            await _db.SaveChangesAsync(ct);
            throw new ApiErrorException(StatusCodes.Status400BadRequest, "file type not allowed");
        }

        var stored = new StoredFile
        {
            Sha256 = "", // filled in Phase 2 after hash verification
            Size = length,
            DetectedMime = detected,
            StorageKey = upload.StorageKey,
            Status = StoredFileStatus.Pending,
            RefCount = 0,
            CreatedAt = DateTime.UtcNow,
        };
        _db.StoredFiles.Add(stored);
        await _db.SaveChangesAsync(ct);

        upload.Status = FileUploadStatus.Completed;
        upload.FileId = stored.Id;
        upload.DetectedMime = detected;
        await _db.SaveChangesAsync(ct);

        return new CompleteFileResponse { FileId = stored.Id, Status = stored.Status, Mime = detected };
    }

    public async Task AbortAsync(long userId, long uploadId, CancellationToken ct)
    {
        var upload = await _db.FileUploads.FirstOrDefaultAsync(u => u.Id == uploadId && u.UserId == userId, ct)
            ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "upload not found");

        if (upload.Status == FileUploadStatus.Pending && upload.StorageUploadId is not null)
            await _storage.AbortAsync(upload.StorageKey, upload.StorageUploadId, ct);

        upload.Status = FileUploadStatus.Aborted;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<DownloadResponse> DownloadAsync(long userId, long attachmentId, CancellationToken ct)
    {
        // {id} is the message_attachment id (permission is per message + room, not per hash).
        var att = await _db.MessageAttachments
                .Include(a => a.Message)
                .Include(a => a.File)
                .FirstOrDefaultAsync(a => a.Id == attachmentId, ct)
            ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "file not found");

        if (!await _access.CanAccessAsync(userId, att.Message.RoomId, ct))
            throw new ApiErrorException(StatusCodes.Status404NotFound, "file not found");

        // Pending OR verified files are downloadable by members (condition 4).
        var dl = await _storage.PresignDownloadAsync(att.File.StorageKey, att.OriginalName, ct);
        return new DownloadResponse { Url = dl.Url, ExpiresIn = dl.ExpiresInSeconds };
    }

    // Reads the object's first bytes (for magic detection) and its length.
    private async Task<(string Mime, long Length)> ReadHeaderAsync(string key, CancellationToken ct)
    {
        using var obj = await _storage.OpenReadAsync(key, ct);
        var buf = new byte[4096];
        var total = 0;
        while (total < buf.Length)
        {
            var read = await obj.Stream.ReadAsync(buf.AsMemory(total, buf.Length - total), ct);
            if (read <= 0) break;
            total += read;
        }
        return (MagicNumbers.Detect(buf.AsSpan(0, total)), obj.Length);
    }
}