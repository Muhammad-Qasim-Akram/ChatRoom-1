using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Files;
using ChatRoom.Api.Realtime;
using ChatRoom.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.BackgroundServices;

// Phase 2: never trust the client's claimed hash. After an upload completes, stream the
// object from storage, compute the real SHA-256 and compare:
//   match    -> status = verified (eligible as a dedup target)
//   mismatch -> status = rejected, delete the object, and clear + broadcast each attachment
public class FileVerificationService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxReadRetryDelay = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<FileVerificationService> _logger;
    private readonly string _bucketName;
    private readonly ConcurrentDictionary<long, ReadRetryState> _readRetries = new();

    private sealed record ReadRetryState(int Failures, DateTime RetryAfterUtc);

    public FileVerificationService(
        IServiceScopeFactory scopeFactory,
        ILogger<FileVerificationService> logger,
        Microsoft.Extensions.Options.IOptions<StorageOptions> storageOptions)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _bucketName = storageOptions.Value.Bucket;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _logger.LogError(ex, "File verification pass failed"); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var manager = scope.ServiceProvider.GetRequiredService<IRoomConnectionManager>();
        var thumbnails = scope.ServiceProvider.GetRequiredService<IThumbnailService>();

        // Only files that have a claimed hash to verify (small files skip hashing entirely).
        var pending = await db.StoredFiles
            .Where(f => f.Status == StoredFileStatus.Pending && f.Sha256 != "")
            .OrderBy(f => f.Id)
            .Take(50)
            .ToListAsync(ct);

        foreach (var file in pending)
        {
            if (_readRetries.TryGetValue(file.Id, out var retry) && retry.RetryAfterUtc > DateTime.UtcNow)
                continue;

            string actual;
            try
            {
                using var obj = await storage.OpenReadAsync(file.StorageKey, ct);
                var hash = await SHA256.HashDataAsync(obj.Stream, ct);
                actual = Convert.ToHexString(hash).ToLowerInvariant();
            }
            catch (Exception ex)
            {
                var retryState = _readRetries.AddOrUpdate(
                    file.Id,
                    _ => new ReadRetryState(1, DateTime.UtcNow.AddMinutes(1)),
                    (_, previous) =>
                    {
                        var failures = Math.Min(previous.Failures + 1, 7);
                        var delayMinutes = Math.Min(1 << (failures - 1), (int)MaxReadRetryDelay.TotalMinutes);
                        return new ReadRetryState(failures, DateTime.UtcNow.AddMinutes(delayMinutes));
                    });
                StorageErrorLog.Log(
                    _logger,
                    _bucketName,
                    $"verification read for file {file.Id}; retry after {retryState.RetryAfterUtc:O}",
                    ex,
                    LogLevel.Warning);
                continue;
            }

            _readRetries.TryRemove(file.Id, out _);

            if (string.Equals(actual, file.Sha256.Trim().ToLowerInvariant(), StringComparison.Ordinal))
            {
                file.Status = StoredFileStatus.Verified;

                // Phase 3: server-side thumbnail for static raster images.
                var thumb = await thumbnails.GenerateAsync(file.StorageKey, file.DetectedMime, ct);
                if (thumb is not null)
                {
                    var thumbStored = new StoredFile
                    {
                        Sha256 = Convert.ToHexString(SHA256.HashData(thumb.Bytes)).ToLowerInvariant(),
                        Size = thumb.Bytes.Length,
                        DetectedMime = "image/webp",
                        StorageKey = thumb.StorageKey,
                        Status = StoredFileStatus.Verified,
                        RefCount = 0,
                        ZeroSince = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow,
                    };
                    db.StoredFiles.Add(thumbStored);
                    await db.SaveChangesAsync(ct);

                    var atts = await db.MessageAttachments.Where(a => a.FileId == file.Id).ToListAsync(ct);
                    foreach (var a in atts)
                    {
                        a.ThumbnailFileId = thumbStored.Id;
                        a.Width = thumb.Width;
                        a.Height = thumb.Height;
                    }
                    await db.SaveChangesAsync(ct);
                }

                await db.SaveChangesAsync(ct);
                continue;
            }

            // Mismatch: reject, delete the object, and notify the room(s) that attachments failed.
            file.Status = StoredFileStatus.Rejected;
            file.RefCount = 0; // rejected files are not referenced anymore
            try { await storage.DeleteAsync(file.StorageKey, ct); } catch { /* best effort */ }

            var attachments = await db.MessageAttachments
                .Include(a => a.Message).ThenInclude(m => m.Room)
                .Where(a => a.FileId == file.Id)
                .ToListAsync(ct);
            var groups = attachments.Select(a => $"chat_{a.Message.Room.Slug}").Distinct().ToList();
            var attachmentIds = attachments.Select(a => a.Id).ToList();
            db.MessageAttachments.RemoveRange(attachments);
            await db.SaveChangesAsync(ct);

            foreach (var id in attachmentIds)
            {
                var frame = JsonSerializer.Serialize(new { type = "attachment_removed", attachment_id = id });
                foreach (var group in groups)
                {
                    try { await manager.BroadcastAsync(group, frame, ct); } catch { /* best effort */ }
                }
            }
        }
    }
}