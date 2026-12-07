using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatRoom.Api.BackgroundServices;

// Deletes abandoned uploads and never-sent files after 24 hours.
// A BackgroundService is a singleton but AppDbContext is scoped, so each pass uses a scope.
public class UploadCleanupService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AgeLimit = TimeSpan.FromHours(24);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UploadCleanupService> _logger;
    private readonly string _bucketName;

    public UploadCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<UploadCleanupService> logger,
        IOptions<StorageOptions> storageOptions)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _bucketName = storageOptions.Value.Bucket;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
        var isNpgsql = db.Database.IsNpgsql();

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
            catch (Exception ex)
            {
                StorageErrorLog.Log(_logger, _bucketName, $"abort upload {u.Id}", ex, LogLevel.Warning);
            }
            u.Status = FileUploadStatus.Aborted;

            // A dedup upload that was abandoned must re-arm the deletion timer for its file
            // (a dedup hit clears zero_since; if the send never happens, restart the 24h clock).
            if (u.FileId is not null)
            {
                var sf = await db.StoredFiles.FirstOrDefaultAsync(x => x.Id == u.FileId, ct);
                if (sf is not null && sf.RefCount == 0 && sf.ZeroSince is null)
                    sf.ZeroSince = DateTime.UtcNow;
            }
        }

        // 2) Stored files whose ref_count has been 0 for > 24h. Thumbnails (referenced via
        //    thumbnail_file_id) are excluded so they live as long as their parent attachment.
        var orphans = await db.StoredFiles
            .AsNoTracking()
            .Where(f => f.RefCount == 0 && f.ZeroSince != null && f.ZeroSince < cutoff
                        && f.Status != StoredFileStatus.Rejected
                        && !db.MessageAttachments.Any(a => a.ThumbnailFileId == f.Id))
            .ToListAsync(ct);

        foreach (var f in orphans)
        {
            // Per-file transaction + row lock: re-check the conditions under the lock so a
            // concurrent dedup hit (which clears zero_since / bumps ref_count) can't be lost.
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var locked = isNpgsql
                ? await db.StoredFiles.FromSqlRaw(
                        "SELECT * FROM stored_files WHERE id = {0} FOR UPDATE", f.Id)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(ct)
                : await db.StoredFiles.AsNoTracking()
                    .Where(x => x.Id == f.Id)
                    .FirstOrDefaultAsync(ct);

            if (locked is not null && locked.RefCount == 0 && locked.ZeroSince is not null && locked.ZeroSince < cutoff)
            {
                // Delete the storage object FIRST, then the row.
                try
                {
                    await storage.DeleteAsync(locked.StorageKey, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    StorageErrorLog.Log(_logger, _bucketName, $"delete file {locked.Id}", ex, LogLevel.Warning);
                    await tx.RollbackAsync(ct);
                    continue;
                }

                await db.StoredFiles
                    .Where(x => x.Id == locked.Id && x.RefCount == 0 &&
                                x.ZeroSince != null && x.ZeroSince < cutoff)
                    .ExecuteDeleteAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        await db.SaveChangesAsync(ct);
    }
}