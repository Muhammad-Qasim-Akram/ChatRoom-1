using System.IdentityModel.Tokens.Jwt;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ChatRoom.Api.Data;
using ChatRoom.Api.Realtime;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ChatRoom.Api.Services;

namespace ChatRoom.Api.Middleware;

// Raw WebSocket endpoint at the SAME path the Django Channels consumer used:
//   ws/chat/{room_slug}/?token=<access>
// It speaks the SAME JSON frames (message / reaction / user_join / user_leave).
// All fan-out goes through IRoomConnectionManager, so this can be swapped for
// SignalR later without touching the frontend.
public class ChatWebSocketMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IRoomConnectionManager _manager;
    private readonly IUserConnectionManager _userConnections;
    private readonly JwtOptions _jwt;

    public ChatWebSocketMiddleware(
        RequestDelegate next,
        IRoomConnectionManager manager,
        IUserConnectionManager userConnections,
        IOptions<JwtOptions> jwt)
    {
        _next = next;
        _manager = manager;
        _userConnections = userConnections;
        _jwt = jwt.Value;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.WebSockets.IsWebSocketRequest &&
            (context.Request.Path == "/ws/user" || context.Request.Path == "/ws/user/"))
        {
            await HandleUserSocketAsync(context);
            return;
        }

        // Only handle websocket requests on /ws/chat/{slug}; everything else flows on.
        if (!context.WebSockets.IsWebSocketRequest ||
            !context.Request.Path.StartsWithSegments("/ws/chat"))
        {
            await _next(context);
            return;
        }

        var slug = context.Request.Path.Value?
            .Substring("/ws/chat".Length).Trim('/') ?? "";
        var group = $"chat_{slug}";

        // 1) Authenticate the access token from ?token= (browsers can't set WS headers).
        var user = await AuthenticateAsync(context);
        if (user is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // 2) Room must exist AND be visible to this user (private/direct => member only).
        //    Non-members get 404 so the room's existence is not leaked.
        var access = context.RequestServices.GetRequiredService<IRoomAccessService>();
        var room = await access.GetAccessibleRoomBySlugAsync(user.Id, slug, CancellationToken.None);
        if (room is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var socket = await context.WebSockets.AcceptWebSocketAsync();
        var connection = new RoomConnection(socket, user.Id);
        await _manager.AddAsync(group, connection, CancellationToken.None);

        var realtime = context.RequestServices.GetRequiredService<IRealtimeService>();
        await realtime.SetOnlineAsync(user, true, CancellationToken.None);
        await _manager.BroadcastAsync(group, JsonSerializer.Serialize(new { type = "user_join", username = user.Username }), CancellationToken.None);

        try
        {
            await ReceiveLoop(socket, connection, user, room, group, realtime);
        }
        finally
        {
            // Disconnect: set offline, broadcast user_leave, drop from group.
            await realtime.SetOnlineAsync(user, false, CancellationToken.None);
            await _manager.BroadcastAsync(group, JsonSerializer.Serialize(new { type = "user_leave", username = user.Username }), CancellationToken.None);
            await _manager.RemoveAsync(group, connection, CancellationToken.None);
            socket.Dispose();
        }
    }

    private async Task HandleUserSocketAsync(HttpContext context)
    {
        var user = await AuthenticateAsync(context);
        if (user is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var socket = await context.WebSockets.AcceptWebSocketAsync();
        var clientId = context.Request.Query["client_id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(clientId) || clientId.Length > 80)
            clientId = Guid.NewGuid().ToString("N");
        var connection = new RoomConnection(socket, user.Id, clientId);
        await _userConnections.AddAsync(user.Id, connection, CancellationToken.None);

        try
        {
            var buffer = new byte[1024];
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(
                    new ArraySegment<byte>(buffer),
                    context.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
            }
        }
        finally
        {
            await _userConnections.RemoveAsync(user.Id, connection, CancellationToken.None);
            if (socket.State == WebSocketState.Open)
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            else if (socket.State == WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            socket.Dispose();
        }
    }

    private async Task ReceiveLoop(
        WebSocket socket,
        RoomConnection connection,
        Data.Entities.User user,
        Data.Entities.Room room,
        string group,
        IRealtimeService realtime)
    {
        var buffer = new byte[8 * 1024];
        while (socket.State == WebSocketState.Open)
        {
            string text;
            using (var ms = new MemoryStream())
            {
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return;
                    ms.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                text = Encoding.UTF8.GetString(ms.ToArray());
            }

            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); }
            catch (JsonException) { continue; } // Django ignored invalid JSON

            using (doc)
            {
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "message" : "message";

                if (type == "message")
                {
                    var content = root.TryGetProperty("message", out var m) ? m.GetString()?.Trim() ?? "" : "";
                    if (content.Length == 0 && !root.TryGetProperty("attachments", out _)) continue;

                    // Optional attachments: [{ upload_id, name }] (validated in the service).
                    var attachments = new List<IncomingAttachment>();
                    if (root.TryGetProperty("attachments", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in arr.EnumerateArray())
                        {
                            // upload_id may arrive as a JSON string or number; accept both.
                            var uploadId = 0L;
                            if (el.TryGetProperty("upload_id", out var u))
                            {
                                if (u.ValueKind == JsonValueKind.String && long.TryParse(u.GetString(), out var uid)) uploadId = uid;
                                else if (u.ValueKind == JsonValueKind.Number && u.TryGetInt64(out var nid)) uploadId = nid;
                            }
                            var name = el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                            if (uploadId > 0) attachments.Add(new IncomingAttachment(uploadId, name));
                        }
                    }

                    var clientMessageId = root.TryGetProperty("client_message_id", out var clientId) &&
                                          clientId.ValueKind == JsonValueKind.String
                        ? clientId.GetString()
                        : null;
                    var frame = await realtime.SaveMessageAsync(
                        user, room, content, attachments, CancellationToken.None, clientMessageId);
                    if (frame is not null)
                    {
                        using var response = JsonDocument.Parse(frame);
                        var responseType = response.RootElement.TryGetProperty("type", out var responseTypeElement)
                            ? responseTypeElement.GetString()
                            : null;
                        if (responseType == "message_error")
                            await connection.SendAsync(frame, CancellationToken.None);
                        else
                            await _manager.BroadcastAsync(group, frame, CancellationToken.None);
                    }
                }
                else if (type == "reaction")
                {
                    var hasId = root.TryGetProperty("message_id", out var idEl);
                    var hasEmoji = root.TryGetProperty("emoji", out var emojiEl);
                    if (!hasId || !hasEmoji) continue;

                    var messageId = idEl.GetInt64();
                    var emoji = emojiEl.GetString() ?? "";
                    if (emoji.Length == 0) continue;

                    var frame = await realtime.ToggleReactionAsync(user, room, messageId, emoji, CancellationToken.None);
                    if (frame is not null) await _manager.BroadcastAsync(group, frame, CancellationToken.None);
                }
                // unknown types are ignored (Django's consumer did the same)
            }
        }
    }

    private async Task<Data.Entities.User?> AuthenticateAsync(HttpContext context)
    {
        var token = context.Request.Query["token"].FirstOrDefault();
        if (string.IsNullOrEmpty(token)) return null;

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey));
        var handler = new JwtSecurityTokenHandler();
        try
        {
            handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = _jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = _jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = key,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
            }, out _);
        }
        catch
        {
            return null; // invalid/expired token -> anonymous (Django closed the socket)
        }

        var principal = handler.ReadJwtToken(token);
        var idClaim = principal.Claims.FirstOrDefault(c =>
            c.Type == ClaimTypes.NameIdentifier || c.Type == JwtRegisteredClaimNames.Sub);
        if (idClaim is null || !long.TryParse(idClaim.Value, out var userId)) return null;

        // Validate token version (Fix 4)
        var tvClaim = principal.Claims.FirstOrDefault(c => c.Type == "tv");
        if (tvClaim is not null && int.TryParse(tvClaim.Value, out var tokenVersion))
        {
            var tokenVersionCache = context.RequestServices.GetRequiredService<ITokenVersionCache>();
            var currentVersion = await tokenVersionCache.GetTokenVersionAsync(userId, context.RequestAborted);
            if (tokenVersion < currentVersion)
            {
                return null; // token revoked
            }
        }

        var db = context.RequestServices.GetRequiredService<AppDbContext>();
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
    }
}