using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace ChatRoom.Api.Realtime;

// Abstraction over the realtime fan-out (Django's channel layer + group_send).
// Kept as an interface so the raw-WebSocket implementation below can later be
// swapped for a SignalR/Redis-backplane one WITHOUT touching the middleware or
// the frontend (decision: Option A, same URL + frames).
public interface IRoomConnectionManager
{
    Task AddAsync(string group, RoomConnection connection, CancellationToken ct);
    Task RemoveAsync(string group, RoomConnection connection, CancellationToken ct);
    Task BroadcastAsync(string group, string json, CancellationToken ct);
    Task CloseAllForUserAsync(long userId, CancellationToken ct);
    Task CloseAllForUserExceptAsync(long userId, string? exceptClientId, CancellationToken ct);
}

// A single WebSocket plus a per-connection send lock.
// ASP.NET forbids concurrent SendAsync on one socket, so sends are serialized.
public sealed class RoomConnection
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    public WebSocket Socket { get; }
    public string ClientId { get; }
    public long UserId { get; }

    public RoomConnection(WebSocket socket, long userId, string? clientId = null)
    {
        Socket = socket;
        UserId = userId;
        ClientId = string.IsNullOrWhiteSpace(clientId) ? Guid.NewGuid().ToString("N") : clientId;
    }

    public async Task SendAsync(string json, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct);
        try
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await Socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        finally
        {
            _sendLock.Release();
        }
    }
}

// Default implementation: in-memory groups keyed by "chat_<slug>" (mirrors Django).
public class WebSocketRoomConnectionManager : IRoomConnectionManager
{
    // group name -> set of connections
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<RoomConnection, byte>> _groups = new();
    // userId -> set of connections (for efficient close-all-for-user)
    private readonly ConcurrentDictionary<long, ConcurrentDictionary<RoomConnection, byte>> _userConnections = new();

    public Task AddAsync(string group, RoomConnection connection, CancellationToken ct)
    {
        var conns = _groups.GetOrAdd(group, _ => new ConcurrentDictionary<RoomConnection, byte>());
        conns[connection] = 0;

        var userConns = _userConnections.GetOrAdd(connection.UserId, _ => new ConcurrentDictionary<RoomConnection, byte>());
        userConns[connection] = 0;

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string group, RoomConnection connection, CancellationToken ct)
    {
        if (_groups.TryGetValue(group, out var conns))
        {
            conns.TryRemove(connection, out _);
            if (conns.IsEmpty) _groups.TryRemove(group, out _);
        }

        if (_userConnections.TryGetValue(connection.UserId, out var userConns))
        {
            userConns.TryRemove(connection, out _);
            if (userConns.IsEmpty) _userConnections.TryRemove(connection.UserId, out _);
        }

        return Task.CompletedTask;
    }

    public async Task BroadcastAsync(string group, string json, CancellationToken ct)
    {
        if (!_groups.TryGetValue(group, out var conns)) return;

        foreach (var conn in conns.Keys.ToList())
        {
            try
            {
                await conn.SendAsync(json, ct);
            }
            catch
            {
                // Dead socket: drop it so future broadcasts skip it.
                await RemoveAsync(group, conn, CancellationToken.None);
            }
        }
    }

    public async Task CloseAllForUserAsync(long userId, CancellationToken ct)
    {
        if (_userConnections.TryGetValue(userId, out var connections))
        {
            foreach (var connection in connections.Keys)
            {
                try
                {
                    if (connection.Socket.State == WebSocketState.Open)
                        await connection.Socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Token revoked", CancellationToken.None);
                    else if (connection.Socket.State == WebSocketState.CloseReceived)
                        await connection.Socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Token revoked", CancellationToken.None);
                }
                catch { }
            }
            connections.Clear();
            _userConnections.TryRemove(userId, out _);
        }
    }

    public async Task CloseAllForUserExceptAsync(long userId, string? exceptClientId, CancellationToken ct)
    {
        if (_userConnections.TryGetValue(userId, out var connections))
        {
            foreach (var connection in connections.Keys.Where(c => c.ClientId != exceptClientId))
            {
                try
                {
                    if (connection.Socket.State == WebSocketState.Open)
                        await connection.Socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Token revoked", CancellationToken.None);
                    else if (connection.Socket.State == WebSocketState.CloseReceived)
                        await connection.Socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Token revoked", CancellationToken.None);
                }
                catch { }
                connections.TryRemove(connection, out _);
            }
        }
    }
}