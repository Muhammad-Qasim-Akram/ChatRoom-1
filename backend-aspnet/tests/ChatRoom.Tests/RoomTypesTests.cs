using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ChatRoom.Tests;

// Phase 5: room types (public / private / direct), member management, user search.
public class RoomTypesTests : IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory = new();

    public Task InitializeAsync() { _factory.EnsureDb(); return Task.CompletedTask; }
    public Task DisposeAsync() { _factory.Dispose(); return Task.CompletedTask; }

    private async Task<HttpClient> AuthedClientAsync(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task<(string token, long userId, string username)> RegAsync(string username)
        => await IntegrationHelpers.RegisterAndLoginAsync(_factory, username, $"{username}@x.com", "secret1");

    private static string? Str(JsonElement el, string prop) => el.GetProperty(prop).GetString();

    [Fact]
    public async Task CreateRoom_Defaults_To_Public_Type()
    {
        var (token, _, _) = await RegAsync("alice");
        var client = await AuthedClientAsync(token);

        var res = await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "General" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("public", Str(body, "type"));
    }

    [Fact]
    public async Task CreateRoom_Private_Type_Honored()
    {
        var (token, _, _) = await RegAsync("alice");
        var client = await AuthedClientAsync(token);

        var res = await client.PostAsJsonAsync("/api/chat/rooms/", new { name = "Secret", type = "private" });
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("private", Str(body, "type"));
    }

    [Fact]
    public async Task DirectRoom_Created_Once_Per_Pair_From_Both_Sides()
    {
        var (aliceTok, aliceId, _) = await RegAsync("alice");
        var (bobTok, bobId, _) = await RegAsync("bob");
        var alice = await AuthedClientAsync(aliceTok);
        var bob = await AuthedClientAsync(bobTok);

        var min = Math.Min(aliceId, bobId);
        var max = Math.Max(aliceId, bobId);
        var expectedSlug = $"direct-{min}-{max}";

        // Alice starts the direct chat.
        var r1 = await (await alice.PostAsJsonAsync("/api/chat/rooms/", new { members = new[] { "bob" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("direct", Str(r1, "type"));
        Assert.Equal(expectedSlug, Str(r1, "slug"));
        Assert.Equal("bob", Str(r1, "name")); // per-viewer: the OTHER user
        Assert.Equal(2, r1.GetProperty("members_count").GetInt32());

        // Bob creates the "same" direct chat from his side -> same room, his own viewer name.
        var r2 = await (await bob.PostAsJsonAsync("/api/chat/rooms/", new { members = new[] { "alice" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expectedSlug, Str(r2, "slug"));
        Assert.Equal(r1.GetProperty("id").GetInt64(), r2.GetProperty("id").GetInt64());
        Assert.Equal("alice", Str(r2, "name"));
    }

    [Fact]
    public async Task DirectRoom_Repeat_Returns_Existing()
    {
        var (token, _, _) = await RegAsync("alice");
        await RegAsync("bob");
        var client = await AuthedClientAsync(token);

        var first = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { members = new[] { "bob" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var second = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { members = new[] { "bob" } }))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(first.GetProperty("id").GetInt64(), second.GetProperty("id").GetInt64());
        Assert.Equal(Str(first, "slug"), Str(second, "slug"));
    }

    [Fact]
    public async Task DirectRoom_Cannot_Be_Made_Public()
    {
        var (token, _, _) = await RegAsync("alice");
        await RegAsync("bob");
        var client = await AuthedClientAsync(token);

        // Even if the caller asks for a public room, one picked user forces a direct (private) room.
        var res = await client.PostAsJsonAsync("/api/chat/rooms/",
            new { name = "ShouldStayDirect", type = "public", members = new[] { "bob" } });
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("direct", Str(body, "type"));
    }

    [Fact]
    public async Task PrivateRoom_Hidden_From_Non_Member()
    {
        var (aliceTok, _, _) = await RegAsync("alice");
        var (carolTok, _, _) = await RegAsync("carol");
        var alice = await AuthedClientAsync(aliceTok);
        var carol = await AuthedClientAsync(carolTok);

        var created = await (await alice.PostAsJsonAsync("/api/chat/rooms/", new { name = "Secret", type = "private" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var slug = Str(created, "slug")!;

        // Detail -> 404 (existence hidden).
        var detail = await carol.GetAsync($"/api/chat/rooms/{slug}/");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);

        // Messages -> 404.
        var messages = await carol.GetAsync($"/api/chat/rooms/{slug}/messages/");
        Assert.Equal(HttpStatusCode.NotFound, messages.StatusCode);

        // Join -> 404 (cannot silently join a private room).
        var join = await carol.PostAsync($"/api/chat/rooms/{slug}/join/", null);
        Assert.Equal(HttpStatusCode.NotFound, join.StatusCode);

        // Not listed for the non-member.
        var list = await (await carol.GetAsync("/api/chat/rooms/")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(list.EnumerateArray(), r => Str(r, "slug") == slug);
    }

    [Fact]
    public async Task Cannot_Add_Members_To_Direct()
    {
        var (token, _, _) = await RegAsync("alice");
        await RegAsync("bob");
        await RegAsync("carol");
        var client = await AuthedClientAsync(token);

        var created = await (await client.PostAsJsonAsync("/api/chat/rooms/", new { members = new[] { "bob" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var slug = Str(created, "slug")!;

        var res = await client.PostAsJsonAsync($"/api/chat/rooms/{slug}/members/", new { members = new[] { "carol" } });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("cannot add members to a direct room", Str(body, "error"));
    }

    [Fact]
    public async Task WebSocket_Rejected_For_Non_Member()
    {
        var (aliceTok, _, _) = await RegAsync("alice");
        var (carolTok, _, _) = await RegAsync("carol");
        var alice = await AuthedClientAsync(aliceTok);

        var created = await (await alice.PostAsJsonAsync("/api/chat/rooms/", new { name = "Secret", type = "private" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var slug = Str(created, "slug")!;

        var wsBase = _factory.Server.BaseAddress.ToString().Replace("http://", "ws://");
        var uri = new Uri($"{wsBase}ws/chat/{slug}/?token={Uri.EscapeDataString(carolTok)}");

        using var socket = new ClientWebSocket();
        var connect = socket.ConnectAsync(uri, CancellationToken.None);
        // Non-member must NOT get an open socket (server returns 404 before accepting).
        await Assert.ThrowsAnyAsync<Exception>(() => connect.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.NotEqual(WebSocketState.Open, socket.State);
    }
}