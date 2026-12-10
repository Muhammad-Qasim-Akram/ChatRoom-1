using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ChatRoom.Api.BackgroundServices;
using ChatRoom.Api.Data.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SkiaSharp;
using Xunit;

namespace ChatRoom.Tests;

// Phase 3: server-side thumbnails + thumbnail download membership.
public class ThumbnailTests : IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory = new();

    public Task InitializeAsync() { _factory.EnsureDb(); return Task.CompletedTask; }
    public Task DisposeAsync() { _factory.Dispose(); return Task.CompletedTask; }

    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    // A real, decodable 100x100 PNG.
    private static byte[] MakePng()
    {
        using var bmp = new SKBitmap(100, 100);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async Task<(HttpClient client, long userId, long roomId)> SetupAsync(string type = "public")
    {
        var (token, userId, _) = await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var room = await (await c.PostAsJsonAsync("/api/chat/rooms/", new { name = "G", type })).Content.ReadFromJsonAsync<JsonElement>();
        return (c, userId, room.GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Verify_GeneratesThumbnail_ForPng()
    {
        var (client, userId, roomId) = await SetupAsync();
        var png = MakePng();
        var sha = Sha256(png);

        var init = await (await client.PostAsJsonAsync("/api/files/init",
            new { name = "a.png", size = png.Length, mime = "image/png", room_id = roomId, sha256 = sha }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var uploadId = init.GetProperty("upload_id").GetInt64();
        _factory.Storage.PutPart(_factory.Storage.LastKey!, 1, png);

        var complete = await (await client.PostAsJsonAsync($"/api/files/{uploadId}/complete",
            new { parts = new[] { new { part_number = 1, etag = "e" } } })).Content.ReadFromJsonAsync<JsonElement>();
        var fileId = complete.GetProperty("file_id").GetInt64();

        // Create a message + attachment so the thumbnail has something to link to.
        using (var db = _factory.CreateContext())
        {
            var msg = new Message { RoomId = roomId, SenderId = userId, Content = "x", Timestamp = DateTime.UtcNow };
            db.Messages.Add(msg);
            await db.SaveChangesAsync();
            db.MessageAttachments.Add(new MessageAttachment { MessageId = msg.Id, FileId = fileId, OriginalName = "a.png", Kind = "image" });
            await db.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var verify = scope.ServiceProvider.GetServices<IHostedService>().OfType<FileVerificationService>().First();
            await verify.RunOnceAsync(CancellationToken.None);
        }

        using var db2 = _factory.CreateContext();
        Assert.Equal(StoredFileStatus.Verified, (await db2.StoredFiles.FindAsync(fileId))!.Status);
        var att = db2.MessageAttachments.First(a => a.FileId == fileId);
        Assert.NotNull(att.ThumbnailFileId); // thumbnail generated and linked
        Assert.Equal(2, db2.StoredFiles.Count()); // original + thumbnail
    }

    [Fact]
    public async Task Thumbnail_NonMember_404_Member_200()
    {
        var (client, userId, roomId) = await SetupAsync("private");
        var png = MakePng();
        var sha = Sha256(png);

        var init = await (await client.PostAsJsonAsync("/api/files/init",
            new { name = "a.png", size = png.Length, mime = "image/png", room_id = roomId, sha256 = sha }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var uploadId = init.GetProperty("upload_id").GetInt64();
        _factory.Storage.PutPart(_factory.Storage.LastKey!, 1, png);
        var complete = await (await client.PostAsJsonAsync($"/api/files/{uploadId}/complete",
            new { parts = new[] { new { part_number = 1, etag = "e" } } })).Content.ReadFromJsonAsync<JsonElement>();
        var fileId = complete.GetProperty("file_id").GetInt64();

        long attachmentId;
        using (var db = _factory.CreateContext())
        {
            var msg = new Message { RoomId = roomId, SenderId = userId, Content = "x", Timestamp = DateTime.UtcNow };
            db.Messages.Add(msg);
            await db.SaveChangesAsync();
            var att = new MessageAttachment { MessageId = msg.Id, FileId = fileId, OriginalName = "a.png", Kind = "image" };
            db.MessageAttachments.Add(att);
            await db.SaveChangesAsync();
            attachmentId = att.Id;
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var verify = scope.ServiceProvider.GetServices<IHostedService>().OfType<FileVerificationService>().First();
            await verify.RunOnceAsync(CancellationToken.None);
        }

        // Non-member.
        var (carolTok, _, _) = await IntegrationHelpers.RegisterAndLoginAsync(_factory, "carol", "c@x.com", "secret123");
        var carol = _factory.CreateClient();
        carol.DefaultRequestHeaders.Authorization = new("Bearer", carolTok);
        var carolThumb = await carol.GetAsync($"/api/files/{attachmentId}/thumbnail");
        Assert.Equal(HttpStatusCode.NotFound, carolThumb.StatusCode);

        // Member.
        var aliceThumb = await client.GetAsync($"/api/files/{attachmentId}/thumbnail");
        Assert.Equal(HttpStatusCode.OK, aliceThumb.StatusCode);
    }
}