using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using ChatRoom.Api.BackgroundServices;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Realtime;
using ChatRoom.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace ChatRoom.Tests;

// Phase 1 file sharing: membership, limits, magic-number type checks, download,
// delete/ref_count, WS attachments, and abandoned-upload cleanup.
public class FileSharingTests : IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory = new();

    public Task InitializeAsync() { _factory.EnsureDb(); return Task.CompletedTask; }
    public Task DisposeAsync() { _factory.Dispose(); return Task.CompletedTask; }

    static readonly byte[] PngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
    static readonly byte[] MzBytes = { 0x4D, 0x5A, 0x00, 0x00 }; // "MZ" -> executable

    private async Task<(string token, long userId, string username)> RegAsync(string username)
        => await IntegrationHelpers.RegisterAndLoginAsync(_factory, username, $"{username}@x.com", "secret1");

    private async Task<HttpClient> AuthedAsync(string token)
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return c;
    }

    private static async Task<long> CreateRoomAsync(HttpClient client, string name, string type = "public")
    {
        var body = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { name, type }))
            .Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt64();
    }

    // Runs /init, pushes one part's bytes into the fake store, then /complete.
    private async Task<(long UploadId, long FileId)> UploadAsync(HttpClient client, long roomId, string name, string mime, byte[] bytes)
    {
        var init = await (await client.PostAsJsonAsync("/api/files/init", new { name, size = bytes.Length, mime, room_id = roomId }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var uploadId = init.GetProperty("upload_id").GetInt64();

        _factory.Storage.PutPart(_factory.Storage.LastKey!, 1, bytes);

        var complete = await (await client.PostAsJsonAsync($"/api/files/{uploadId}/complete",
            new { parts = new[] { new { part_number = 1, etag = "etag1" } } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        return (uploadId, complete.GetProperty("file_id").GetInt64());
    }

    [Fact]
    public async Task Init_PrivateRoom_NonMember_404()
    {
        var (aliceTok, _, _) = await RegAsync("alice");
        var (carolTok, _, _) = await RegAsync("carol");
        var alice = await AuthedAsync(aliceTok);
        var carol = await AuthedAsync(carolTok);
        var roomId = await CreateRoomAsync(alice, "Secret", "private");

        var res = await carol.PostAsJsonAsync("/api/files/init", new { name = "a.png", size = 10, mime = "image/png", room_id = roomId });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Init_SizeLimit_Exceeded_400()
    {
        Environment.SetEnvironmentVariable("Storage__Limits__MaxFileSize", "10");
        using var f = new CustomWebApplicationFactory();
        f.EnsureDb();
        try
        {
            var (_, userId, _) = await IntegrationHelpers.RegisterAndLoginAsync(f, "alice", "a@x.com", "secret1");
            var c = f.CreateClient();
            var token = (await (await c.PostAsJsonAsync("/api/auth/login/", new { username = "alice", password = "secret1" }))
                .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access").GetString()!;
            c.DefaultRequestHeaders.Authorization = new("Bearer", token);

            var room = await (await c.PostAsJsonAsync("/api/chat/rooms/", new { name = "G" })).Content.ReadFromJsonAsync<JsonElement>();
            var roomId = room.GetProperty("id").GetInt64();

            var res = await c.PostAsJsonAsync("/api/files/init", new { name = "big.bin", size = 100, mime = "application/octet-stream", room_id = roomId });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }
        finally { Environment.SetEnvironmentVariable("Storage__Limits__MaxFileSize", null); }
    }

    [Fact]
    public async Task Complete_ImageMismatch_400()
    {
        var (tok, _, _) = await RegAsync("alice");
        var client = await AuthedAsync(tok);
        var roomId = await CreateRoomAsync(client, "G");

        var res = await client.PostAsJsonAsync("/api/files/init", new { name = "fake.png", size = 5, mime = "image/png", room_id = roomId });
        var uploadId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("upload_id").GetInt64();
        _factory.Storage.PutPart(_factory.Storage.LastKey!, 1, Encoding.ASCII.GetBytes("hello"));

        var complete = await client.PostAsJsonAsync($"/api/files/{uploadId}/complete", new { parts = new[] { new { part_number = 1, etag = "e" } } });
        Assert.Equal(HttpStatusCode.BadRequest, complete.StatusCode);
    }

    [Fact]
    public async Task Complete_BlockedExecutable_400()
    {
        var (tok, _, _) = await RegAsync("alice");
        var client = await AuthedAsync(tok);
        var roomId = await CreateRoomAsync(client, "G");

        var init = await (await client.PostAsJsonAsync("/api/files/init", new { name = "evil.exe", size = MzBytes.Length, mime = "application/octet-stream", room_id = roomId }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var uploadId = init.GetProperty("upload_id").GetInt64();
        _factory.Storage.PutPart(_factory.Storage.LastKey!, 1, MzBytes);

        var complete = await client.PostAsJsonAsync($"/api/files/{uploadId}/complete", new { parts = new[] { new { part_number = 1, etag = "e" } } });
        Assert.Equal(HttpStatusCode.BadRequest, complete.StatusCode);
    }

    [Fact]
    public async Task Complete_ValidPng_ReturnsPending()
    {
        var (tok, _, _) = await RegAsync("alice");
        var client = await AuthedAsync(tok);
        var roomId = await CreateRoomAsync(client, "G");

        var (_, fileId) = await UploadAsync(client, roomId, "ok.png", "image/png", PngBytes);
        Assert.True(fileId > 0);

        using var db = _factory.CreateContext();
        var stored = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId);
        Assert.Equal(StoredFileStatus.Pending, stored!.Status);
        Assert.Equal("image/png", stored.DetectedMime);
    }

    [Fact]
    public async Task Download_NonMember_404_Member_200()
    {
        var (aliceTok, aliceId, _) = await RegAsync("alice");
        var (carolTok, _, _) = await RegAsync("carol");
        var alice = await AuthedAsync(aliceTok);
        var carol = await AuthedAsync(carolTok);
        var roomId = await CreateRoomAsync(alice, "Secret", "private");

        var (_, fileId) = await UploadAsync(alice, roomId, "ok.png", "image/png", PngBytes);

        long attachmentId;
        using (var db = _factory.CreateContext())
        {
            var msg = new Message { RoomId = roomId, SenderId = aliceId, Content = "x", Timestamp = DateTime.UtcNow };
            db.Messages.Add(msg);
            await db.SaveChangesAsync();
            var att = new MessageAttachment { MessageId = msg.Id, FileId = fileId, OriginalName = "ok.png", Kind = "image" };
            db.MessageAttachments.Add(att);
            await db.SaveChangesAsync();
            attachmentId = att.Id;
        }

        var carolDl = await carol.GetAsync($"/api/files/{attachmentId}/download");
        Assert.Equal(HttpStatusCode.NotFound, carolDl.StatusCode);

        var aliceDl = await alice.GetAsync($"/api/files/{attachmentId}/download");
        Assert.Equal(HttpStatusCode.OK, aliceDl.StatusCode);
        var body = await aliceDl.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrEmpty(body.GetProperty("url").GetString()));
    }

    [Fact]
    public async Task Delete_SenderOnly_Idempotent_RefCount()
    {
        var (aliceTok, aliceId, _) = await RegAsync("alice");
        var (bobTok, _, _) = await RegAsync("bob");
        var alice = await AuthedAsync(aliceTok);
        var bob = await AuthedAsync(bobTok);
        var roomId = await CreateRoomAsync(alice, "G");
        var (_, fileId) = await UploadAsync(alice, roomId, "ok.png", "image/png", PngBytes);

        long messageId;
        using (var db = _factory.CreateContext())
        {
            var msg = new Message { RoomId = roomId, SenderId = aliceId, Content = "x", Timestamp = DateTime.UtcNow };
            db.Messages.Add(msg);
            await db.SaveChangesAsync();
            db.MessageAttachments.Add(new MessageAttachment { MessageId = msg.Id, FileId = fileId, OriginalName = "ok.png", Kind = "image" });
            var stored = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId);
            stored!.RefCount = 1;
            await db.SaveChangesAsync();
            messageId = msg.Id;
        }

        // Non-sender cannot delete.
        var forbidden = await bob.DeleteAsync($"/api/chat/messages/{messageId}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Sender deletes; ref_count drops to 0.
        var del = await alice.DeleteAsync($"/api/chat/messages/{messageId}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);
        using (var db = _factory.CreateContext())
        {
            Assert.Equal(0, (await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId))!.RefCount);
            Assert.Empty(db.MessageAttachments.Where(a => a.MessageId == messageId));
        }

        // Second delete is a no-op (idempotent).
        var again = await alice.DeleteAsync($"/api/chat/messages/{messageId}");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

[Fact]
    public async Task Ws_MessageWithAttachment_IncrementsRefCount_AndFrameHasAttachments()
    {
        // Service-level test of the WS send path (SaveMessageAsync) using the in-memory DB.
        var (db, _) = await TestDb.NewAsync();

        var alice = new User { Username = "alice", Password = "x", DateJoined = DateTime.UtcNow };
        db.Users.Add(alice);
        await db.SaveChangesAsync();

        var room = new Room { Name = "G", Slug = "g", CreatedAt = DateTime.UtcNow, RoomType = RoomTypes.Public };
        room.Members.Add(alice);
        db.Rooms.Add(room);
        await db.SaveChangesAsync();

        var stored = new StoredFile
        {
            Sha256 = "", Size = 5, DetectedMime = "image/png", StorageKey = "k",
            Status = StoredFileStatus.Pending, RefCount = 0, CreatedAt = DateTime.UtcNow,
        };
        db.StoredFiles.Add(stored);
        await db.SaveChangesAsync();

        var upload = new FileUpload
        {
            UserId = alice.Id, RoomId = room.Id, StorageKey = "k", OriginalName = "ok.png",
            Size = 5, DetectedMime = "image/png", Status = FileUploadStatus.Completed,
            FileId = stored.Id, CreatedAt = DateTime.UtcNow,
        };
        db.FileUploads.Add(upload);
        await db.SaveChangesAsync();

        var svc = new RealtimeService(db, new RoomAccessService(db), new WebSocketRoomConnectionManager());
        var frame = await svc.SaveMessageAsync(alice, room, "hi",
            new[] { new IncomingAttachment(upload.Id, "ok.png") }, CancellationToken.None);

        Assert.NotNull(frame);
        Assert.Contains("\"attachments\":[", frame);
        Assert.Contains("ok.png", frame);
        Assert.Equal(1, (await db.StoredFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == stored.Id))!.RefCount);
    }

    [Fact]
    public async Task Cleanup_AbandonsOldUploads_AndUnsentFiles()
    {
        var (tok, userId, _) = await RegAsync("alice");
        var client = await AuthedAsync(tok);
        var roomId = await CreateRoomAsync(client, "G");
        using (var db = _factory.CreateContext())
        {
            db.FileUploads.Add(new FileUpload
            {
                UserId = userId, RoomId = roomId, StorageKey = "k1", Size = 5,
                Status = FileUploadStatus.Pending, CreatedAt = DateTime.UtcNow.AddHours(-25),
            });
            db.StoredFiles.Add(new StoredFile
            {
                Sha256 = "abc", Size = 5, DetectedMime = "image/png", StorageKey = "k2",
                Status = StoredFileStatus.Pending, RefCount = 0, CreatedAt = DateTime.UtcNow.AddHours(-25),
            });
            await db.SaveChangesAsync();
        }

        using var scope = _factory.Services.CreateScope();
        var cleanup = scope.ServiceProvider.GetServices<IHostedService>().OfType<UploadCleanupService>().First();
        await cleanup.CleanupOnceAsync(CancellationToken.None);

        using var db2 = _factory.CreateContext();
        Assert.All(db2.FileUploads, u => Assert.Equal(FileUploadStatus.Aborted, u.Status));
        Assert.Empty(db2.StoredFiles);
    }
}