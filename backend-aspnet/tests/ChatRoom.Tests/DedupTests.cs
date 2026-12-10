using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChatRoom.Api.BackgroundServices;
using ChatRoom.Api.Data.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace ChatRoom.Tests;

// Phase 2 dedup: possession check, hash verification, and non-reusability of rejected files.
public class DedupTests
{
    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    // Each test uses a fresh factory with hashing enabled for small files (MinHashSkip=0).
    private static CustomWebApplicationFactory MakeFactory()
    {
        Environment.SetEnvironmentVariable("Storage__Limits__MinHashSkipBytes", "0");
        var f = new CustomWebApplicationFactory();
        f.EnsureDb();
        return f;
    }

    private static void ResetEnv() => Environment.SetEnvironmentVariable("Storage__Limits__MinHashSkipBytes", null);

    private static async Task<(HttpClient client, long roomId)> SetupAsync(CustomWebApplicationFactory f)
    {
        var (token, _, _) = await IntegrationHelpers.RegisterAndLoginAsync(f, "alice", "a@x.com", "secret123");
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var room = await (await c.PostAsJsonAsync("/api/chat/rooms/", new { name = "G" })).Content.ReadFromJsonAsync<JsonElement>();
        return (c, room.GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task DedupHit_CorrectProof_MarksCompleted_AndNoNewFile()
    {
        var f = MakeFactory();
        try
        {
            var (client, roomId) = await SetupAsync(f);
            var data = Encoding.ASCII.GetBytes(new string('a', 1000));
            var sha = Sha256(data);

            // Pre-existing VERIFIED file in storage.
            long existingId;
            using (var db = f.CreateContext())
            {
                var stored = new StoredFile
                {
                    Sha256 = sha, Size = data.Length, DetectedMime = "application/octet-stream",
                    StorageKey = "vk", Status = StoredFileStatus.Verified, RefCount = 0, CreatedAt = DateTime.UtcNow,
                };
                db.StoredFiles.Add(stored);
                await db.SaveChangesAsync();
                existingId = stored.Id;
            }
            f.Storage.PutObject("vk", data);

            var init = await (await client.PostAsJsonAsync("/api/files/init",
                new { name = "a.bin", size = data.Length, mime = "application/octet-stream", room_id = roomId, sha256 = sha }))
                .Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(init.GetProperty("dedup").GetBoolean());
            var uploadId = init.GetProperty("upload_id").GetInt64();

            var proofs = new List<object>();
            foreach (var r in init.GetProperty("ranges").EnumerateArray())
            {
                var off = r.GetProperty("offset").GetInt64();
                var len = r.GetProperty("length").GetInt32();
                var slice = data.Skip((int)off).Take(len).ToArray();
                proofs.Add(new { offset = off, length = len, sha256 = Sha256(slice) });
            }

            var pos = await client.PostAsJsonAsync($"/api/files/{uploadId}/possession", new { proofs });
            Assert.Equal(HttpStatusCode.OK, pos.StatusCode);

            using var db2 = f.CreateContext();
            Assert.Equal(FileUploadStatus.Completed, (await db2.FileUploads.FindAsync(uploadId))!.Status);
            Assert.Equal(1, db2.StoredFiles.Count()); // no new stored file created
            Assert.Equal(existingId, (await db2.FileUploads.FindAsync(uploadId))!.FileId);
        }
        finally { ResetEnv(); f.Dispose(); }
    }

    [Fact]
    public async Task DedupHit_WrongProof_Rejected()
    {
        var f = MakeFactory();
        try
        {
            var (client, roomId) = await SetupAsync(f);
            var data = Encoding.ASCII.GetBytes(new string('b', 1000));
            var sha = Sha256(data);

            using (var db = f.CreateContext())
            {
                db.StoredFiles.Add(new StoredFile
                {
                    Sha256 = sha, Size = data.Length, DetectedMime = "application/octet-stream",
                    StorageKey = "vk", Status = StoredFileStatus.Verified, RefCount = 0, CreatedAt = DateTime.UtcNow,
                });
                await db.SaveChangesAsync();
            }
            f.Storage.PutObject("vk", data);

            var init = await (await client.PostAsJsonAsync("/api/files/init",
                new { name = "a.bin", size = data.Length, mime = "application/octet-stream", room_id = roomId, sha256 = sha }))
                .Content.ReadFromJsonAsync<JsonElement>();
            var uploadId = init.GetProperty("upload_id").GetInt64();

            // Wrong proofs (hash of zeros).
            var wrong = Sha256(new byte[64]);
            var proofs = new List<object>();
            foreach (var r in init.GetProperty("ranges").EnumerateArray())
                proofs.Add(new { offset = r.GetProperty("offset").GetInt64(), length = r.GetProperty("length").GetInt32(), sha256 = wrong });

            var pos = await client.PostAsJsonAsync($"/api/files/{uploadId}/possession", new { proofs });
            Assert.Equal(HttpStatusCode.BadRequest, pos.StatusCode);

            using var db2 = f.CreateContext();
            Assert.Equal(FileUploadStatus.Pending, (await db2.FileUploads.FindAsync(uploadId))!.Status);
        }
        finally { ResetEnv(); f.Dispose(); }
    }

    [Fact]
    public async Task DedupHit_EmptyProofs_Rejected()
    {
        var f = MakeFactory();
        try
        {
            var (client, roomId) = await SetupAsync(f);
            var data = Encoding.ASCII.GetBytes(new string('c', 1000));
            var sha = Sha256(data);
            using (var db = f.CreateContext())
            {
                db.StoredFiles.Add(new StoredFile
                {
                    Sha256 = sha,
                    Size = data.Length,
                    DetectedMime = "application/octet-stream",
                    StorageKey = "vk",
                    Status = StoredFileStatus.Verified,
                    RefCount = 0,
                    CreatedAt = DateTime.UtcNow,
                });
                await db.SaveChangesAsync();
            }
            f.Storage.PutObject("vk", data);

            var init = await (await client.PostAsJsonAsync("/api/files/init",
                new { name = "a.bin", size = data.Length, mime = "application/octet-stream", room_id = roomId, sha256 = sha }))
                .Content.ReadFromJsonAsync<JsonElement>();
            var uploadId = init.GetProperty("upload_id").GetInt64();

            var response = await client.PostAsJsonAsync($"/api/files/{uploadId}/possession", new { proofs = Array.Empty<object>() });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var db2 = f.CreateContext();
            Assert.Equal(FileUploadStatus.Pending, (await db2.FileUploads.FindAsync(uploadId))!.Status);
        }
        finally { ResetEnv(); f.Dispose(); }
    }

    [Fact]
    public async Task HashMismatch_Rejected_Deleted_NotReusable()
    {
        var f = MakeFactory();
        try
        {
            var (client, roomId) = await SetupAsync(f);
            var bytes = Encoding.ASCII.GetBytes("hello");
            var claimed = Sha256(Encoding.ASCII.GetBytes("different")); // lie about the hash

            var init = await (await client.PostAsJsonAsync("/api/files/init",
                new { name = "a.bin", size = bytes.Length, mime = "application/octet-stream", room_id = roomId, sha256 = claimed }))
                .Content.ReadFromJsonAsync<JsonElement>();
            var uploadId = init.GetProperty("upload_id").GetInt64();
            f.Storage.PutPart(f.Storage.LastKey!, 1, bytes);

            var complete = await client.PostAsJsonAsync($"/api/files/{uploadId}/complete",
                new { parts = new[] { new { part_number = 1, etag = "e" } } });
            Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
            var fileId = (await complete.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("file_id").GetInt64();

            // Run the verification pass.
            using (var scope = f.Services.CreateScope())
            {
                var verify = scope.ServiceProvider.GetServices<IHostedService>().OfType<FileVerificationService>().First();
                await verify.RunOnceAsync(CancellationToken.None);
            }

            using var db = f.CreateContext();
            Assert.Equal(StoredFileStatus.Rejected, (await db.StoredFiles.FindAsync(fileId))!.Status);

            // A rejected file is not a dedup target: a new /init with the same hash must NOT dedup.
            var init2 = await (await client.PostAsJsonAsync("/api/files/init",
                new { name = "a.bin", size = bytes.Length, mime = "application/octet-stream", room_id = roomId, sha256 = claimed }))
                .Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(init2.GetProperty("dedup").GetBoolean());
        }
        finally { ResetEnv(); f.Dispose(); }
    }

    [Fact]
    public async Task Verification_ReadFailureUsesBackoffAndLeavesFilePending()
    {
        var f = MakeFactory();
        try
        {
            f.Storage.FailReads = true;
            long fileId;
            using (var db = f.CreateContext())
            {
                var file = new StoredFile
                {
                    Sha256 = Sha256(Encoding.ASCII.GetBytes("expected")),
                    Size = 8,
                    DetectedMime = "application/octet-stream",
                    StorageKey = "temporarily-unavailable",
                    Status = StoredFileStatus.Pending,
                    RefCount = 0,
                    CreatedAt = DateTime.UtcNow,
                };
                db.StoredFiles.Add(file);
                await db.SaveChangesAsync();
                fileId = file.Id;
            }

            using (var scope = f.Services.CreateScope())
            {
                var verify = scope.ServiceProvider.GetServices<IHostedService>().OfType<FileVerificationService>().First();
                await verify.RunOnceAsync(CancellationToken.None);
                await verify.RunOnceAsync(CancellationToken.None);
            }

            Assert.Equal(1, f.Storage.OpenReadCalls);
            using var check = f.CreateContext();
            Assert.Equal(StoredFileStatus.Pending, (await check.StoredFiles.FindAsync(fileId))!.Status);
        }
        finally { ResetEnv(); f.Dispose(); }
    }
}