using System.Globalization;
using System.Text.Json;
using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.Realtime;

public interface IRealtimeService
{
    Task SetOnlineAsync(User user, bool online, CancellationToken ct);
    Task<string?> SaveMessageAsync(User user, Room room, string content, CancellationToken ct);
    Task<string?> ToggleReactionAsync(User user, Room room, long messageId, string emoji, CancellationToken ct);
}

// Business logic for the WebSocket consumer (Django's ChatConsumer helpers).
// Returns the JSON frame to broadcast to the room group (null = nothing to send).
public class RealtimeService : IRealtimeService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;

    // snake_case + the same timestamp format Django used (str(datetime) -> "YYYY-MM-DD HH:MM:SS+00:00").
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public RealtimeService(AppDbContext db, IRoomAccessService access)
    {
        _db = db;
        _access = access;
    }

    public async Task SetOnlineAsync(User user, bool online, CancellationToken ct)
    {
        var profile = await _db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id, ct);
        if (profile is null) return;          // Django swallowed errors here too
        profile.IsOnline = online;
        profile.LastSeen = DateTime.UtcNow;   // auto_now
        await _db.SaveChangesAsync(ct);
    }

    public async Task<string?> SaveMessageAsync(User user, Room room, string content, CancellationToken ct)
    {
        // Defense in depth: even if a socket is open, a non-member cannot post.
        if (!await _access.CanAccessAsync(user.Id, room.Id, ct)) return null;

        var message = new Message
        {
            RoomId = room.Id,
            SenderId = user.Id,
            Content = content,
            Timestamp = DateTime.UtcNow,
        };
        _db.Messages.Add(message);
        await _db.SaveChangesAsync(ct);

        // Create a Notification for every room member except the sender (bulk_create).
        var recipients = await _db.Rooms
            .Where(r => r.Id == room.Id)
            .SelectMany(r => r.Members)
            .Where(u => u.Id != user.Id)
            .ToListAsync(ct);

        if (recipients.Count > 0)
        {
            var preview = $"{user.Username}: {Truncate(content, 80)}";
            _db.Notifications.AddRange(recipients.Select(member => new Notification
            {
                RecipientId = member.Id,
                SenderId = user.Id,
                NotifType = Notification.TypeMessage,
                Preview = preview,
                RoomId = room.Id,
                CreatedAt = DateTime.UtcNow,
            }));
            await _db.SaveChangesAsync(ct);
        }

        return JsonSerializer.Serialize(new
        {
            type = "message",
            message_id = message.Id,
            message = content,
            username = user.Username,
            timestamp = FormatTimestamp(message.Timestamp),
        }, JsonOpts);
    }

    public async Task<string?> ToggleReactionAsync(User user, Room room, long messageId, string emoji, CancellationToken ct)
    {
        var message = await _db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct);
        if (message is null)
        {
            // Django broadcast action 'error' when the message is missing.
            return JsonSerializer.Serialize(new
            {
                type = "reaction",
                message_id = messageId,
                emoji,
                username = user.Username,
                action = "error",
            }, JsonOpts);
        }

        // Non-members cannot react, even over an open socket.
        if (!await _access.CanAccessAsync(user.Id, room.Id, ct)) return null;

        var existing = await _db.MessageReactions
            .FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == user.Id && r.Emoji == emoji, ct);

        string action;
        if (existing is not null)
        {
            _db.MessageReactions.Remove(existing);
            action = "removed";
        }
        else
        {
            _db.MessageReactions.Add(new MessageReaction
            {
                MessageId = messageId,
                UserId = user.Id,
                Emoji = emoji,
                CreatedAt = DateTime.UtcNow,
            });
            action = "added";
        }
        await _db.SaveChangesAsync(ct);

        return JsonSerializer.Serialize(new
        {
            type = "reaction",
            message_id = messageId,
            emoji,
            username = user.Username,
            action,
        }, JsonOpts);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private static string FormatTimestamp(DateTime t) =>
        t.ToString("yyyy-MM-dd HH:mm:sszzz", CultureInfo.InvariantCulture);
}