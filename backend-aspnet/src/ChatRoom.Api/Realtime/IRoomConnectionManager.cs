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
}

// A single WebSocket plus a per-connection send lock.
// ASP.NET forbids concurrent SendAsync on one socket, so sends are serialized.
public sealed class RoomConnection
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    public WebSocket Socket { get; }
    public string ClientId { get; }

    public RoomConnection(WebSocket socket, string? clientId = null)
    {
        Socket = socket;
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

    public Task AddAsync(string group, RoomConnection connection, CancellationToken ct)
    {
        var conns = _groups.GetOrAdd(group, _ => new ConcurrentDictionary<RoomConnection, byte>());
        conns[connection] = 0;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string group, RoomConnection connection, CancellationToken ct)
    {
        if (_groups.TryGetValue(group, out var conns))
        {
            conns.TryRemove(connection, out _);
            if (conns.IsEmpty) _groups.TryRemove(group, out _);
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
}