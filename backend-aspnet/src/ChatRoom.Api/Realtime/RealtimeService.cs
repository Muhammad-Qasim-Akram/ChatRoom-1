using System.Globalization;
using System.Text.Json;
using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Services;
using ChatRoom.Api.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatRoom.Api.Realtime;

// One attachment the client wants to attach to a message (by upload id).
public sealed record IncomingAttachment(long UploadId, string Name);

public interface IRealtimeService
{
    Task SetOnlineAsync(User user, bool online, CancellationToken ct);
    Task<string?> SaveMessageAsync(
        User user,
        Room room,
        string content,
        IReadOnlyList<IncomingAttachment> attachments,
        CancellationToken ct,
        string? clientMessageId = null);
    Task<string?> ToggleReactionAsync(User user, Room room, long messageId, string emoji, CancellationToken ct);
    Task BroadcastMessageDeletedAsync(Room room, long messageId, CancellationToken ct);
    Task BroadcastAttachmentRemovedAsync(Room room, long attachmentId, CancellationToken ct);
}

// Business logic for the WebSocket consumer (Django's ChatConsumer helpers).
// Returns the JSON frame to broadcast to the room group (null = nothing to send).
public class RealtimeService : IRealtimeService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IRoomConnectionManager _manager;
    private readonly IUserConnectionManager _userConnections;
    private readonly int _maxFilesPerMessage;

    // snake_case + the same timestamp format Django used (str(datetime) -> "YYYY-MM-DD HH:MM:SS+00:00").
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new UtcDateTimeJsonConverter() },
    };

    public RealtimeService(
        AppDbContext db,
        IRoomAccessService access,
        IRoomConnectionManager manager,
        IUserConnectionManager userConnections,
        IOptions<StorageOptions> storage)
    {
        _db = db;
        _access = access;
        _manager = manager;
        _userConnections = userConnections;
        _maxFilesPerMessage = storage.Value.Limits.MaxFilesPerMessage;
    }

    public async Task SetOnlineAsync(User user, bool online, CancellationToken ct)
    {
        var profile = await _db.UserProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id, ct);
        if (profile is null) return;          // Django swallowed errors here too
        profile.IsOnline = online;
        profile.LastSeen = DateTime.UtcNow;   // auto_now
        await _db.SaveChangesAsync(ct);
    }

    public async Task<string?> SaveMessageAsync(
        User user,
        Room room,
        string content,
        IReadOnlyList<IncomingAttachment> attachments,
        CancellationToken ct,
        string? clientMessageId = null)
    {
        // Defense in depth: even if a socket is open, a non-member cannot post.
        if (!await _access.CanAccessAsync(user.Id, room.Id, ct)) return null;
        if (attachments.Count > _maxFilesPerMessage)
            return SerializeMessageError("too_many_attachments", clientMessageId);

        // Resolve + validate attachments. A file may be referenced only after its upload
        // completed and the magic-number check passed (condition 1): completed upload, owned
        // by the sender, destined for THIS room. Any invalid attachment rejects the message.
        var resolved = new List<(StoredFile File, string OriginalName)>();
        foreach (var a in attachments)
        {
            var up = await _db.FileUploads.FirstOrDefaultAsync(u =>
                u.Id == a.UploadId && u.UserId == user.Id &&
                u.Status == FileUploadStatus.Completed && u.RoomId == room.Id && u.FileId != null, ct);
            if (up is null)
                return SerializeMessageError("attachment_unavailable", clientMessageId);

            var file = await _db.StoredFiles.FirstOrDefaultAsync(f => f.Id == up.FileId, ct);
            if (file is null || file.Status == StoredFileStatus.Rejected)
                return SerializeMessageError("attachment_unavailable", clientMessageId);

            resolved.Add((file, up.OriginalName));
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var message = new Message
        {
            RoomId = room.Id,
            SenderId = user.Id,
            Content = content,
            Timestamp = DateTime.UtcNow,
        };
        _db.Messages.Add(message);
        await _db.SaveChangesAsync(ct);

        // Create attachments + bump ref_count (atomic UPDATE) in the same transaction.
        var attachmentDtos = new List<Dtos.AttachmentDto>();
        foreach (var (file, originalName) in resolved)
        {
            var kind = file.DetectedMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? AttachmentKind.Image : AttachmentKind.File;

            var att = new MessageAttachment
            {
                MessageId = message.Id,
                FileId = file.Id,
                OriginalName = originalName,
                Kind = kind,
            };
            _db.MessageAttachments.Add(att);
            await _db.SaveChangesAsync(ct); // get att.Id for the frame

            await _db.Database.ExecuteSqlRawAsync(
                "UPDATE stored_files SET ref_count = ref_count + 1, zero_since = NULL WHERE id = {0}",
                new object[] { file.Id }, ct);

            attachmentDtos.Add(new Dtos.AttachmentDto
            {
                Id = att.Id,
                Name = originalName,
                Size = file.Size,
                Mime = file.DetectedMime,
                Kind = kind,
            });
        }

        // Create a Notification for every room member except the sender (bulk_create).
        var recipients = await _db.Rooms
            .Where(r => r.Id == room.Id)
            .SelectMany(r => r.RoomMembers)
            .Where(u => u.UserId != user.Id)
            .ToListAsync(ct);

        if (recipients.Count > 0)
        {
            var preview = $"{user.Username}: {Truncate(content, 80)}";
            _db.Notifications.AddRange(recipients.Select(member => new Notification
            {
                RecipientId = member.UserId,
                SenderId = user.Id,
                NotifType = Notification.TypeMessage,
                Preview = preview,
                RoomId = room.Id,
                CreatedAt = DateTime.UtcNow,
            }));
            await _db.SaveChangesAsync(ct);
        }

        // Step 3: advance the room's last-message pointer and the sender's own
        // read pointer (the sender has by definition read up to their message).
        var trackedRoom = await _db.Rooms.FirstAsync(r => r.Id == room.Id, ct);
        trackedRoom.LastMessageId = message.Id;
        trackedRoom.LastMessageAt = message.Timestamp;
        var senderMember = await _db.RoomMembers.FirstOrDefaultAsync(m => m.RoomId == room.Id && m.UserId == user.Id, ct);
        if (senderMember is not null)
            senderMember.LastReadMessageId = message.Id;
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        // Step 3 review: room_activity on each member's /ws/user sockets so
        // sidebars update last_message + unread without polling. Sent to EVERY
        // member; unread_count is per-recipient (sender's own is computed from
        // their just-advanced read pointer).
        await BroadcastRoomActivityAsync(user, room, message, resolved, ct);

        return JsonSerializer.Serialize(new
        {
            type = "message",
            message_id = message.Id,
            message = content,
            username = user.Username,
            timestamp = FormatTimestamp(message.Timestamp),
            client_message_id = clientMessageId,
            attachments = attachmentDtos, // additive; old clients ignore it
        }, JsonOpts);
    }

    private async Task BroadcastRoomActivityAsync(
        User sender, Room room, Message message,
        List<(StoredFile File, string OriginalName)> resolved, CancellationToken ct)
    {
        var members = await _db.RoomMembers.AsNoTracking()
            .Where(m => m.RoomId == room.Id)
            .Select(m => new { m.UserId, m.LastReadMessageId })
            .ToListAsync(ct);
        if (members.Count == 0) return;

        var minThreshold = members.Min(m => m.LastReadMessageId ?? 0);
        var recent = await _db.Messages.AsNoTracking()
            .Where(m => m.RoomId == room.Id && m.Id > minThreshold)
            .Select(m => new { m.Id, m.SenderId })
            .ToListAsync(ct);

        string kind;
        string preview;
        if (string.IsNullOrWhiteSpace(message.Content)
            && resolved.Any(r => r.File.DetectedMime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)))
        {
            kind = "voice";
            preview = Truncate(resolved[0].OriginalName, 120);
        }
        else if (string.IsNullOrWhiteSpace(message.Content) && resolved.Count > 0)
        {
            kind = "file";
            preview = Truncate(resolved[0].OriginalName, 120);
        }
        else
        {
            kind = "text";
            preview = Truncate(message.Content, 120);
        }

        var lastMessage = new
        {
            id = message.Id,
            kind,
            preview,
            sender_username = sender.Username,
            sender_display_name = string.IsNullOrEmpty(sender.DisplayName) ? sender.Username : sender.DisplayName,
            created_at = message.Timestamp,
        };

        foreach (var member in members)
        {
            var threshold = member.LastReadMessageId ?? 0;
            var unread = recent.Count(m => m.Id > threshold && m.SenderId != member.UserId);
            var frame = new
            {
                type = "room_activity",
                room_slug = room.Slug,
                last_message = lastMessage,
                unread_count = unread,
            };
            var json = JsonSerializer.Serialize(frame, JsonOpts);
            await _userConnections.SendToUserAsync(member.UserId, json, ct);
        }
    }

    private static string SerializeMessageError(string code, string? clientMessageId) =>
        JsonSerializer.Serialize(new
        {
            type = "message_error",
            code,
            client_message_id = clientMessageId,
        }, JsonOpts);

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

    public Task BroadcastMessageDeletedAsync(Room room, long messageId, CancellationToken ct)
        => _manager.BroadcastAsync($"chat_{room.Slug}",
            JsonSerializer.Serialize(new { type = "message_deleted", message_id = messageId }), ct);

    public Task BroadcastAttachmentRemovedAsync(Room room, long attachmentId, CancellationToken ct)
        => _manager.BroadcastAsync($"chat_{room.Slug}",
            JsonSerializer.Serialize(new { type = "attachment_removed", attachment_id = attachmentId }), ct);

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private static string FormatTimestamp(DateTime t) =>
        t.ToString("yyyy-MM-dd HH:mm:sszzz", CultureInfo.InvariantCulture);
}


