using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChatRoom.Api.Data.Entities;
using Xunit;

namespace ChatRoom.Tests;

public class ChatTests : IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory = new();

    public Task InitializeAsync() { _factory.EnsureDb(); return Task.CompletedTask; }
    public Task DisposeAsync() { _factory.Dispose(); return Task.CompletedTask; }

    private async Task<HttpClient> AuthedClientAsync(string username)
    {
        var token = await LoginToken(username);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task<string> LoginToken(string username)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login/", new { username, password = "secret123" });
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access").GetString()!;
    }

    [Fact]
    public async Task CreateRoom_Slugifies_Name_And_Counts_Members()
    {
        await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");

        var res = await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "My Room!" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("my-room", body.GetProperty("slug").GetString());
        Assert.Equal(1, body.GetProperty("members_count").GetInt32());
        Assert.Equal(0, body.GetProperty("message_count").GetInt32());
    }

    [Fact]
    public async Task ListRooms_Returns_Array()
    {
        await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");
        await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "General" });

        var res = await client.GetAsync("/api/chat/rooms/");
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Equal(1, body.GetArrayLength());
    }

    [Fact]
    public async Task JoinRoom_Returns_Joined_Message()
    {
        await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");

        var res = await client.PostAsync("/api/chat/rooms/general/join/", null);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode); // room doesn't exist yet

        await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "General" });
        var res2 = await client.PostAsync("/api/chat/rooms/general/join/", null);
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
        var body = await res2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("joined General", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task RoomDetail_Returns_RecentMessages_And_Message_History_Paginates()
    {
        var (_, userId, _) = await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");
        var room = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "General" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var roomId = room.GetProperty("id").GetInt64();

        // seed 3 messages
        for (var i = 0; i < 3; i++)
            await IntegrationHelpers.CreateMessageAsync(_factory, roomId, userId, $"msg{i}");

        var detail = await (await client.GetAsync("/api/chat/rooms/general/")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, detail.GetProperty("recent_messages").GetArrayLength());

        var history = await (await client.GetAsync("/api/chat/rooms/general/messages/")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, history.GetArrayLength());
        // ascending order (oldest first) like Django's reversed(list(queryset))
        Assert.Equal("msg0", history[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task React_Toggles_201_Then_200()
    {
        var (_, userId, _) = await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");
        var room = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "General" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var messageId = await IntegrationHelpers.CreateMessageAsync(_factory, room.GetProperty("id").GetInt64(), userId, "hi");

        var added = await client.PostAsJsonAsync($"/api/chat/messages/{messageId}/react/", new { emoji = "👍" });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var removed = await client.PostAsJsonAsync($"/api/chat/messages/{messageId}/react/", new { emoji = "👍" });
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Contains("reaction removed", (await removed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }

    [Fact]
    public async Task React_Without_Emoji_Returns_400_Error()
    {
        var (_, userId, _) = await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");
        var room = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "General" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var messageId = await IntegrationHelpers.CreateMessageAsync(_factory, room.GetProperty("id").GetInt64(), userId, "hi");

        var res = await client.PostAsJsonAsync($"/api/chat/messages/{messageId}/react/", new { emoji = "" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("emoji is required", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Notifications_Unread_Count_Read_And_List()
    {
        var (_, userId, _) = await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        var client = await AuthedClientAsync("alice");

        using (var db = _factory.CreateContext())
        {
            db.Notifications.Add(new Notification
            {
                RecipientId = userId, SenderId = userId, NotifType = "message",
                Preview = "hi", IsRead = false, CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var count1 = await (await client.GetAsync("/api/chat/notifications/unread-count/")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, count1.GetProperty("count").GetInt32());

        var list = await (await client.GetAsync("/api/chat/notifications/")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, list.GetArrayLength());

        var read = await client.PostAsync("/api/chat/notifications/read/", null);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var count2 = await (await client.GetAsync("/api/chat/notifications/unread-count/")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, count2.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Profile_Update_Other_User_Forbidden_Then_Own_Allowed()
    {
        await IntegrationHelpers.RegisterAndLoginAsync(_factory, "alice", "a@x.com", "secret123");
        await IntegrationHelpers.RegisterAndLoginAsync(_factory, "bob", "b@x.com", "secret123");
        var client = await AuthedClientAsync("alice");

        var forbidden = await client.PutAsJsonAsync("/api/chat/profile/bob/", new { bio = "hack", avatar_url = "" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Contains("not your profile", (await forbidden.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        var ok = await client.PutAsJsonAsync("/api/chat/profile/alice/", new { bio = "hello", avatar_url = "http://x/y.png" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("hello", body.GetProperty("bio").GetString());
        Assert.Equal("http://x/y.png", body.GetProperty("avatar_url").GetString());
    }
}