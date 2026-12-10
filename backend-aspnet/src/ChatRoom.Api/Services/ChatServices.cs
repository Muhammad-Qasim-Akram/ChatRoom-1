using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Realtime;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.Services;

// ============================ ROOMS ============================

public interface IRoomsService
{
    Task<List<RoomDto>> ListAsync(long userId, CancellationToken ct);
    Task<RoomDto> CreateAsync(long userId, CreateRoomRequest req, CancellationToken ct);
    Task<RoomDetailDto?> GetBySlugAsync(long userId, string slug, CancellationToken ct);
    Task<string?> JoinAsync(long userId, string slug, CancellationToken ct); // null => room not found / not accessible
    Task<RoomDto> AddMembersAsync(long userId, string slug, List<string> usernames, CancellationToken ct);
    Task<RoomDto?> RemoveMemberAsync(long userId, string slug, string username, CancellationToken ct);
    Task<bool> LeaveAsync(long userId, string slug, CancellationToken ct);
    Task<bool> DeleteAsync(long userId, string slug, CancellationToken ct);
    Task<List<UserSearchResultDto>> SearchUsersAsync(long userId, string query, CancellationToken ct);
}

public class RoomsService : IRoomsService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IUserConnectionManager _userConnections;
    public RoomsService(AppDbContext db, IRoomAccessService access, IUserConnectionManager userConnections)
    {
        _db = db;
        _access = access;
        _userConnections = userConnections;
    }

    public async Task<List<RoomDto>> ListAsync(long userId, CancellationToken ct)
    {
        // Only rooms the user may see: public OR the user is a member.
        // For direct rooms the title is the OTHER user's name (computed per viewer).
        return await _db.Rooms.AsNoTracking()
            .Where(r => r.RoomType == RoomTypes.Public || r.Members.Any(u => u.Id == userId))
            .OrderBy(r => r.Name)
            .Select(r => new RoomDto
            {
                Id = r.Id,
                Name = r.RoomType == RoomTypes.Direct
                    ? (r.Members.Where(m => m.Id != userId).Select(m => m.Username).FirstOrDefault() ?? r.Name)
                    : r.Name,
                Slug = r.Slug,
                CreatedAt = r.CreatedAt,
                Type = r.RoomType,
                MessageCount = r.Messages.Count,
                MembersCount = r.Members.Count,
            })
            .ToListAsync(ct);
    }

    public async Task<RoomDto> CreateAsync(long userId, CreateRoomRequest req, CancellationToken ct)
    {
        var creator = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");

        // Resolve the requested member usernames to users (excluding the creator).
        var requested = (req.Members ?? new List<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        requested.RemoveAll(n => string.Equals(n, creator.Username, StringComparison.OrdinalIgnoreCase));

        var others = requested.Count == 0
            ? new List<User>()
            : await _db.Users.Where(u => requested.Contains(u.Username)).ToListAsync(ct);

        // Exactly ONE other user => direct room (always private, exactly 2 members, one per pair).
        if (others.Count == 1)
            return await CreateDirectAsync(userId, creator, others[0], ct);

        // Otherwise a normal room; the user picks public or private (missing => public).
        var type = string.Equals(req.Type, RoomTypes.Private, StringComparison.OrdinalIgnoreCase)
            ? RoomTypes.Private
            : RoomTypes.Public;

        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["name"] = new[] { "This field is required." }
            });

        if (await _db.Rooms.AnyAsync(r => r.Name == name, ct))
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["name"] = new[] { "room with this name already exists." }
            });

        var room = new Room
        {
            Name = name,
            Slug = Slugify.SlugifyString(name),
            CreatedAt = DateTime.UtcNow,
            RoomType = type,
            CreatedBy = userId,
        };
        room.Members.Add(creator);
        foreach (var u in others) room.Members.Add(u);

        _db.Rooms.Add(room);
        await _db.SaveChangesAsync(ct);
        return await GetDtoByIdAsync(userId, room.Id, ct);
    }

    private async Task<RoomDto> CreateDirectAsync(long userId, User creator, User other, CancellationToken ct)
    {
        var min = Math.Min(userId, other.Id);
        var max = Math.Max(userId, other.Id);
        var pairKey = $"{min}:{max}";

        // Already exists? Return it (do not create a second direct room for the pair).
        var existing = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.PairKey == pairKey, ct);
        if (existing is not null)
            return await GetDtoByIdAsync(userId, existing.Id, ct);

        var slug = $"direct-{min}-{max}";
        var room = new Room
        {
            Name = slug,          // stored name is the stable slug; the DTO shows the other user's name
            Slug = slug,
            CreatedAt = DateTime.UtcNow,
            RoomType = RoomTypes.Direct,
            PairKey = pairKey,
            CreatedBy = userId,
        };
        room.Members.Add(creator);
        room.Members.Add(other);

        _db.Rooms.Add(room);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The DB unique index (pair_key, direct only) rejected a concurrent create.
            // The other request won the race -> return the existing room.
            _db.ChangeTracker.Clear();
            var again = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.PairKey == pairKey, ct);
            if (again is not null)
                return await GetDtoByIdAsync(userId, again.Id, ct);
            throw;
        }

        return await GetDtoByIdAsync(userId, room.Id, ct);
    }

    public async Task<RoomDetailDto?> GetBySlugAsync(long userId, string slug, CancellationToken ct)
    {
        var room = await _access.GetAccessibleRoomBySlugAsync(userId, slug, ct);
        if (room is null) return null;

        var recent = await MessageQueries.ProjectAsync(
            _db,
            _db.Messages.AsNoTracking().Where(m => m.RoomId == room.Id),
            take: 50, beforeId: null, ct);

        var dto = await GetDtoByIdAsync(userId, room.Id, ct);
        
        // Get members for the room
        var members = await _db.Rooms.AsNoTracking()
            .Where(r => r.Id == room.Id)
            .SelectMany(r => r.Members)
            .Select(u => new UserSearchResultDto { Id = u.Id, Username = u.Username, Email = u.Email })
            .ToListAsync(ct);

        return new RoomDetailDto
        {
            Id = dto.Id,
            Name = dto.Name,
            Slug = dto.Slug,
            CreatedAt = dto.CreatedAt,
            Type = dto.Type,
            MessageCount = dto.MessageCount,
            MembersCount = dto.MembersCount,
            RecentMessages = recent,
            Members = members,
            CreatedBy = room.CreatedBy,
        };
    }

    public async Task<string?> JoinAsync(long userId, string slug, CancellationToken ct)
    {
        // Non-members of a private/direct room get null (=> 404) instead of joining.
        var accessible = await _access.GetAccessibleRoomBySlugAsync(userId, slug, ct);
        if (accessible is null) return null;

        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == accessible.Id, ct)
            ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "room not found");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");

        var alreadyMember = await _db.Rooms.AsNoTracking()
            .AnyAsync(r => r.Id == room.Id && r.Members.Any(u => u.Id == userId), ct);
        if (!alreadyMember)
        {
            room.Members.Add(user);
            await _db.SaveChangesAsync(ct);
        }

        return $"joined {room.Name}";
    }

        public async Task<RoomDto> AddMembersAsync(long userId, string slug, List<string> usernames, CancellationToken ct)
        {
            var room = await _db.Rooms.Include(r => r.Members).FirstOrDefaultAsync(r => r.Slug == slug, ct)
                ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "room not found");

            // Direct rooms are fixed at exactly 2 members.
            if (room.RoomType == RoomTypes.Direct)
                throw new ApiErrorException(StatusCodes.Status400BadRequest, "cannot add members to a direct room");

            // Only the creator may add members.
            if (room.CreatedBy != userId)
                throw new ApiErrorException(StatusCodes.Status403Forbidden, "only the creator can add members");

            var names = (usernames ?? new List<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var toAdd = await _db.Users.Where(u => names.Contains(u.Username)).ToListAsync(ct);

            foreach (var u in toAdd)
            {
                if (!room.Members.Any(m => m.Id == u.Id))
                    room.Members.Add(u);
            }
            await _db.SaveChangesAsync(ct);

            // Create notification for each added user AND broadcast in real-time
            var creator = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            var creatorName = creator?.Username ?? "Someone";
            
            foreach (var u in toAdd)
            {
                var notification = new Notification
                {
                    RecipientId = u.Id,
                    SenderId = userId,
                    NotifType = Notification.TypeMessage,
                    Preview = $"You were added to {room.Name}",
                    RoomId = room.Id,
                    CreatedAt = DateTime.UtcNow,
                };
                _db.Notifications.Add(notification);
            }
            await _db.SaveChangesAsync(ct);

            // Broadcast notifications in real-time to added users
            foreach (var u in toAdd)
            {
                var notification = await _db.Notifications
                    .Where(n => n.RecipientId == u.Id && n.SenderId == userId && n.RoomId == room.Id)
                    .OrderByDescending(n => n.CreatedAt)
                    .FirstAsync(ct);

                var frame = new
                {
                    type = "notification",
                    notification = new
                    {
                        id = notification.Id,
                        sender_username = creatorName,
                        notif_type = notification.NotifType,
                        preview = notification.Preview,
                        room_slug = room.Slug,
                        is_read = notification.IsRead,
                        created_at = notification.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    }
                };

                var json = System.Text.Json.JsonSerializer.Serialize(frame, new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower
                });
                await _userConnections.SendToUserAsync(u.Id, json, ct);
            }

            return await GetDtoByIdAsync(userId, room.Id, ct);
        }

        public async Task<RoomDto?> RemoveMemberAsync(long userId, string slug, string username, CancellationToken ct)
        {
            var room = await _db.Rooms.Include(r => r.Members).FirstOrDefaultAsync(r => r.Slug == slug, ct);
            if (room is null) return null;

            // Only the creator may remove members.
            if (room.CreatedBy != userId)
                throw new ApiErrorException(StatusCodes.Status403Forbidden, "only the creator can remove members");

            // Cannot remove self (use leave instead)
            var currentUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (currentUser is not null && string.Equals(currentUser.Username, username, StringComparison.OrdinalIgnoreCase))
                throw new ApiErrorException(StatusCodes.Status400BadRequest, "use leave room to remove yourself");

            // Direct rooms: cannot remove the other person
            if (room.RoomType == RoomTypes.Direct)
                throw new ApiErrorException(StatusCodes.Status400BadRequest, "cannot remove members from a direct room");

            var userToRemove = await _db.Users.FirstOrDefaultAsync(u => u.Username == username, ct);
            if (userToRemove is null)
                throw new ApiErrorException(StatusCodes.Status404NotFound, "user not found");

            if (!room.Members.Any(m => m.Id == userToRemove.Id))
                throw new ApiErrorException(StatusCodes.Status404NotFound, "user is not a member of this room");

            room.Members.Remove(userToRemove);
            await _db.SaveChangesAsync(ct);

            return await GetDtoByIdAsync(userId, room.Id, ct);
        }

        public async Task<bool> LeaveAsync(long userId, string slug, CancellationToken ct)
        {
            var room = await _db.Rooms.Include(r => r.Members).FirstOrDefaultAsync(r => r.Slug == slug, ct);
            if (room is null) return false;

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null) return false;

            // Direct rooms: leaving deletes the room
            if (room.RoomType == RoomTypes.Direct)
            {
                _db.Rooms.Remove(room);
                await _db.SaveChangesAsync(ct);
                return true;
            }

            if (!room.Members.Any(m => m.Id == userId))
                return false;

            room.Members.Remove(user);
            await _db.SaveChangesAsync(ct);

            // If creator leaves and room has no members, delete it
            if (room.CreatedBy == userId && room.Members.Count == 0)
            {
                _db.Rooms.Remove(room);
                await _db.SaveChangesAsync(ct);
            }

            return true;
        }

        public async Task<bool> DeleteAsync(long userId, string slug, CancellationToken ct)
        {
            var room = await _db.Rooms.Include(r => r.Members).FirstOrDefaultAsync(r => r.Slug == slug, ct);
            if (room is null) return false;

            // Only the creator may delete the room.
            if (room.CreatedBy != userId)
                throw new ApiErrorException(StatusCodes.Status403Forbidden, "only the creator can delete the room");

            _db.Rooms.Remove(room);
            await _db.SaveChangesAsync(ct);
            return true;
        }

        public async Task<List<UserSearchResultDto>> SearchUsersAsync(long userId, string query, CancellationToken ct)
        {
            var q = query?.Trim() ?? "";
            if (q.Length < 2) return new List<UserSearchResultDto>(); // minimum 2 chars

            // Search by username prefix OR email prefix, exclude the caller, max 10, only id + username.
            return await _db.Users.AsNoTracking()
                .Where(u => u.Id != userId && (u.Username.StartsWith(q) || u.Email.StartsWith(q)))
                .OrderBy(u => u.Username)
                .Take(10)
                .Select(u => new UserSearchResultDto { Id = u.Id, Username = u.Username, Email = u.Email })
                .ToListAsync(ct);
        }

    // Single-room projection (per-viewer name for direct + counts).
    private async Task<RoomDto> GetDtoByIdAsync(long userId, long roomId, CancellationToken ct)
        => await _db.Rooms.AsNoTracking().Where(r => r.Id == roomId)
            .Select(r => new RoomDto
            {
                Id = r.Id,
                Name = r.RoomType == RoomTypes.Direct
                    ? (r.Members.Where(m => m.Id != userId).Select(m => m.Username).FirstOrDefault() ?? r.Name)
                    : r.Name,
                Slug = r.Slug,
                CreatedAt = r.CreatedAt,
                Type = r.RoomType,
                MessageCount = r.Messages.Count,
                MembersCount = r.Members.Count,
            })
            .FirstAsync(ct);
}

// ============================ MESSAGES ============================

public interface IMessagesService
{
    Task<List<MessageDto>> ListAsync(long userId, string slug, long? beforeId, CancellationToken ct);
    Task<(int Status, object Body)> DeleteAsync(long userId, long messageId, CancellationToken ct);
}

public class MessagesService : IMessagesService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IRoomConnectionManager _manager;
    public MessagesService(AppDbContext db, IRoomAccessService access, IRoomConnectionManager manager)
    {
        _db = db;
        _access = access;
        _manager = manager;
    }

    public async Task<List<MessageDto>> ListAsync(long userId, string slug, long? beforeId, CancellationToken ct)
    {
        var room = await _access.GetAccessibleRoomBySlugAsync(userId, slug, ct);
        if (room is null)
        {
            // Keep Django's behavior for an unknown slug (empty list), but hide existing
            // private/direct rooms behind a 404.
            var exists = await _db.Rooms.AsNoTracking().AnyAsync(r => r.Slug == slug, ct);
            if (exists) throw new ApiErrorException(StatusCodes.Status404NotFound, "Not found.");
            return new List<MessageDto>();
        }

        var query = _db.Messages.AsNoTracking().Where(m => m.RoomId == room.Id);
        return await MessageQueries.ProjectAsync(_db, query, take: 30, beforeId, ct);
    }

    public async Task<(int Status, object Body)> DeleteAsync(long userId, long messageId, CancellationToken ct)
    {
        var message = await _db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct);
        // Idempotent: deleting an already-gone message changes nothing (condition 3).
        if (message is null)
            return (StatusCodes.Status200OK, new { message = "deleted" });

        if (message.SenderId != userId)
            throw new ApiErrorException(StatusCodes.Status403Forbidden, "not your message");

        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == message.RoomId, ct) ?? message.Room;
        var attachments = await _db.MessageAttachments.Where(a => a.MessageId == messageId).ToListAsync(ct);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        foreach (var att in attachments)
        {
            // Single atomic conditional UPDATE. The statement itself takes the row lock,
            // so it serializes with a concurrent dedup hit that clears zero_since (no
            // separate SELECT ... FOR UPDATE needed, which Npgsql EF can't compose).
            // GREATEST on PostgreSQL, MAX on SQLite; both floor ref_count at 0 and
            // maintain zero_since (set when it reaches 0, cleared while above 0).
            var floor = _db.Database.IsNpgsql() ? "GREATEST" : "MAX";
            await _db.Database.ExecuteSqlRawAsync(
                $"UPDATE stored_files SET ref_count = {floor}(ref_count - 1, 0), " +
                $"zero_since = CASE WHEN {floor}(ref_count - 1, 0) = 0 THEN {{1}} ELSE NULL END WHERE id = {{0}}",
                new object[] { att.FileId, DateTime.UtcNow }, ct);
        }

        try
        {
            _db.MessageAttachments.RemoveRange(attachments);
            _db.Messages.Remove(message);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent request already deleted this message/its attachments.
            // Delete is idempotent (condition 3): treat the race as success.
            await tx.RollbackAsync(ct);
            return (StatusCodes.Status200OK, new { message = "deleted" });
        }

        await _manager.BroadcastAsync($"chat_{room.Slug}",
            System.Text.Json.JsonSerializer.Serialize(new { type = "message_deleted", message_id = messageId }), ct);

        return (StatusCodes.Status200OK, new { message = "deleted" });
    }
}

// ============================ REACTIONS ============================

public interface IReactionsService
{
    Task<(int Status, object Body)> ToggleAsync(long messageId, long userId, string? emoji, CancellationToken ct);
}

public class ReactionsService : IReactionsService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    public ReactionsService(AppDbContext db, IRoomAccessService access)
    {
        _db = db;
        _access = access;
    }

    public async Task<(int Status, object Body)> ToggleAsync(long messageId, long userId, string? emoji, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(emoji))
            throw new ApiErrorException(StatusCodes.Status400BadRequest, "emoji is required");

        var message = await _db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct);
        if (message is null)
            throw new ApiErrorException(StatusCodes.Status404NotFound, "message not found");

        // Must be able to access the message's room (private/direct => member only).
        if (!await _access.CanAccessAsync(userId, message.RoomId, ct))
            throw new ApiErrorException(StatusCodes.Status404NotFound, "message not found");

        var existing = await _db.MessageReactions
            .FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == userId && r.Emoji == emoji, ct);

        if (existing is not null)
        {
            _db.MessageReactions.Remove(existing);
            await _db.SaveChangesAsync(ct);
            return (StatusCodes.Status200OK, new { message = "reaction removed" });
        }

        var reaction = new MessageReaction
        {
            MessageId = messageId,
            UserId = userId,
            Emoji = emoji,
            CreatedAt = DateTime.UtcNow,
        };
        _db.MessageReactions.Add(reaction);
        await _db.SaveChangesAsync(ct);

        var dto = new MessageReactionDto
        {
            Id = reaction.Id,
            Message = reaction.MessageId,
            User = reaction.UserId,
            Username = (await _db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct)).Username,
            Emoji = reaction.Emoji,
            CreatedAt = reaction.CreatedAt,
        };
        return (StatusCodes.Status201Created, dto);
    }
}

// ============================ NOTIFICATIONS ============================

public interface INotificationsService
{
    Task<List<NotificationDto>> ListUnreadAsync(long userId, CancellationToken ct);
    Task MarkAllReadAsync(long userId, CancellationToken ct);
    Task<int> UnreadCountAsync(long userId, CancellationToken ct);
}

public class NotificationsService : INotificationsService
{
    private readonly AppDbContext _db;
    public NotificationsService(AppDbContext db) => _db = db;

    // A notification is only visible if its room is accessible to the user
    // (null room => legacy notification, always visible to its recipient).
    // This predicate is translatable to SQL so it runs in the database.
    private static IQueryable<Notification> Accessible(IQueryable<Notification> q, long userId) =>
        q.Where(n => n.Room == null
                  || n.Room.RoomType == RoomTypes.Public
                  || n.Room.Members.Any(u => u.Id == userId));

    public async Task<List<NotificationDto>> ListUnreadAsync(long userId, CancellationToken ct)
    {
        return await Accessible(_db.Notifications.AsNoTracking()
            .Where(n => n.RecipientId == userId && !n.IsRead), userId)
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new NotificationDto
            {
                Id = n.Id,
                SenderUsername = n.Sender.Username,
                NotifType = n.NotifType,
                Preview = n.Preview,
                RoomSlug = n.Room != null ? n.Room.Slug : null,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt,
            })
            .ToListAsync(ct);
    }

    public async Task MarkAllReadAsync(long userId, CancellationToken ct)
    {
        await _db.Notifications
            .Where(n => n.RecipientId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
    }

    public Task<int> UnreadCountAsync(long userId, CancellationToken ct)
        => Accessible(_db.Notifications.Where(n => n.RecipientId == userId && !n.IsRead), userId)
            .CountAsync(ct);
}

// ============================ PROFILE ============================

public interface IProfileService
{
    Task<UserProfileDto?> GetAsync(string username, CancellationToken ct);
    Task<UserProfileDto?> UpdateAsync(string username, long userId, UpdateProfileRequest req, CancellationToken ct);
}

public class ProfileService : IProfileService
{
    private readonly AppDbContext _db;
    public ProfileService(AppDbContext db) => _db = db;

    public async Task<UserProfileDto?> GetAsync(string username, CancellationToken ct)
    {
        var p = await _db.UserProfiles.AsNoTracking()
            .Include(p => p.User)
            .FirstOrDefaultAsync(p => p.User.Username == username, ct);
        return p is null ? null : Map(p);
    }

    public async Task<UserProfileDto?> UpdateAsync(string username, long userId, UpdateProfileRequest req, CancellationToken ct)
    {
        var p = await _db.UserProfiles
            .Include(p => p.User)
            .FirstOrDefaultAsync(p => p.User.Username == username, ct);
        if (p is null) return null;

        if (p.UserId != userId)
            throw new ApiErrorException(StatusCodes.Status403Forbidden, "not your profile");

        if (req.Bio is not null) p.Bio = req.Bio;
        if (req.AvatarUrl is not null) p.AvatarUrl = req.AvatarUrl;
        p.LastSeen = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Map(p);
    }

    private static UserProfileDto Map(UserProfile p) => new()
    {
        Username = p.User.Username,
        Email = p.User.Email,
        Bio = p.Bio,
        AvatarUrl = p.AvatarUrl,
        IsOnline = p.IsOnline,
        LastSeen = p.LastSeen,
    };
}

// Shared projection that reproduces Django's message-history logic:
//   order by -timestamp, filter id < before, take N, then reverse to ascending.
internal static class MessageQueries
{
    public static async Task<List<MessageDto>> ProjectAsync(
        AppDbContext db, IQueryable<Message> query, int take, long? beforeId, CancellationToken ct)
    {
        var q = query.AsNoTracking();
        if (beforeId is not null)
            q = q.Where(m => m.Id < beforeId);

        var list = await q
            .OrderByDescending(m => m.Timestamp)
            .Take(take)
            .Select(m => new MessageDto
            {
                Id = m.Id,
                Room = m.RoomId,
                Sender = m.SenderId,
                SenderUsername = m.Sender.Username,
                Content = m.Content,
                Timestamp = m.Timestamp,
                MessageType = m.MessageType,
                CallId = m.CallId,
                Reactions = m.Reactions
                    .OrderBy(r => r.CreatedAt)
                    .Select(r => new MessageReactionDto
                    {
                        Id = r.Id,
                        Message = r.MessageId,
                        User = r.UserId,
                        Username = r.User.Username,
                        Emoji = r.Emoji,
                        CreatedAt = r.CreatedAt,
                    })
                    .ToList(),
            })
            .ToListAsync(ct);

        list.Reverse(); // ascending, oldest -> newest

        var messageIds = list.Select(m => m.Id).ToArray();
        if (messageIds.Length == 0) return list;

        var attachmentRows = await db.MessageAttachments
            .Where(a => messageIds.Contains(a.MessageId))
            .Select(a => new
            {
                a.MessageId,
                a.Id,
                Name = a.OriginalName,
                Size = a.File.Size,
                Mime = a.File.DetectedMime,
                a.Kind,
            })
            .ToListAsync(ct);

        var attachmentsByMessage = attachmentRows
            .GroupBy(a => a.MessageId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(a => new AttachmentDto
                {
                    Id = a.Id,
                    Name = a.Name,
                    Size = a.Size,
                    Mime = a.Mime,
                    Kind = a.Kind,
                }).ToList());

        foreach (var message in list)
            if (attachmentsByMessage.TryGetValue(message.Id, out var attachments))
                message.Attachments = attachments;

        return list;
    }
}