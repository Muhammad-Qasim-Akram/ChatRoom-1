using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.BackgroundServices;

// Deletes abandoned uploads and never-sent files after 24 hours (Phase 1 requirement).
// Runs on a timer; each pass uses its own DI scope (a BackgroundService is a singleton,
// but AppDbContext is scoped, so we must create a scope per iteration).
public class UploadCleanupService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AgeLimit = TimeSpan.FromHours(24);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UploadCleanupService> _logger;

    public UploadCleanupService(IServiceScopeFactory scopeFactory, ILogger<UploadCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait a bit before the first pass so startup isn't slowed down.
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try { await CleanupOnceAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _logger.LogError(ex, "Upload cleanup pass failed"); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    // Public so tests can run a single pass deterministically.
    public async Task CleanupOnceAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var cutoff = DateTime.UtcNow - AgeLimit;

        // 1) Unfinished multipart uploads: abort them and mark the row aborted.
        var staleUploads = await db.FileUploads
            .Where(u => u.Status == FileUploadStatus.Pending && u.CreatedAt < cutoff)
            .ToListAsync(ct);
        foreach (var u in staleUploads)
        {
            try
            {
                if (u.StorageUploadId is not null)
                    await storage.AbortAsync(u.StorageKey, u.StorageUploadId, ct);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Abort failed for upload {Id}", u.Id); }
            u.Status = FileUploadStatus.Aborted;
        }

        // 2) Stored files that were uploaded but never attached to a message (ref_count 0).
        //    Thumbnails (referenced via thumbnail_file_id) are excluded so they live as
        //    long as their parent attachment does.
        var orphans = await db.StoredFiles
            .Where(f => f.RefCount == 0 && f.Status != StoredFileStatus.Rejected && f.CreatedAt < cutoff
                        && !db.MessageAttachments.Any(a => a.ThumbnailFileId == f.Id))
            .ToListAsync(ct);
        foreach (var f in orphans)
        {
            try { await storage.DeleteAsync(f.StorageKey, ct); }
            catch (Exception ex) { _logger.LogWarning(ex, "Delete failed for file {Id}", f.Id); }
            db.StoredFiles.Remove(f);
        }

        await db.SaveChangesAsync(ct);
    }
}