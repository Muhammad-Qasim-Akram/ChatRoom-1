using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.Services;

// ============================ ROOMS ============================

public interface IRoomsService
{
    Task<List<RoomDto>> ListAsync(long userId, CancellationToken ct);
    Task<RoomDto> CreateAsync(string name, long userId, CancellationToken ct);
    Task<RoomDetailDto?> GetBySlugAsync(long userId, string slug, CancellationToken ct);
    Task<string?> JoinAsync(long userId, string slug, CancellationToken ct); // null => room not found / not accessible
}

public class RoomsService : IRoomsService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    public RoomsService(AppDbContext db, IRoomAccessService access)
    {
        _db = db;
        _access = access;
    }

    public async Task<List<RoomDto>> ListAsync(long userId, CancellationToken ct)
    {
        // Only rooms the user may see: public OR the user is a member.
        // (Direct/private rooms the user is not in are hidden.)
        return await _db.Rooms.AsNoTracking()
            .Where(r => r.RoomType == RoomTypes.Public || r.Members.Any(u => u.Id == userId))
            .OrderBy(r => r.Name)
            .Select(r => new RoomDto
            {
                Id = r.Id,
                Name = r.Name,
                Slug = r.Slug,
                CreatedAt = r.CreatedAt,
                MessageCount = r.Messages.Count,
                MembersCount = r.Members.Count,
            })
            .ToListAsync(ct);
    }

    public async Task<RoomDto> CreateAsync(string name, long userId, CancellationToken ct)
    {
        // DRF unique validator on name.
        if (await _db.Rooms.AnyAsync(r => r.Name == name, ct))
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["name"] = new[] { "room with this name already exists." }
            });

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");

        var room = new Room
        {
            Name = name,
            Slug = Slugify.SlugifyString(name), // RoomSerializer.create slugifies the name
            CreatedAt = DateTime.UtcNow,
            RoomType = RoomTypes.Public,        // default; Phase 3 adds type/direct handling
        };
        room.Members.Add(user); // perform_create adds the creator to members

        _db.Rooms.Add(room);
        await _db.SaveChangesAsync(ct);

        return new RoomDto
        {
            Id = room.Id,
            Name = room.Name,
            Slug = room.Slug,
            CreatedAt = room.CreatedAt,
            MessageCount = 0,
            MembersCount = 1,
        };
    }

    public async Task<RoomDetailDto?> GetBySlugAsync(long userId, string slug, CancellationToken ct)
    {
        // Single visibility check: null => not found OR not allowed (controller -> 404).
        var room = await _access.GetAccessibleRoomBySlugAsync(userId, slug, ct);
        if (room is null) return null;

        var recent = await MessageQueries.ProjectAsync(
            _db.Messages.AsNoTracking().Where(m => m.RoomId == room.Id),
            take: 50, beforeId: null, ct);

        return new RoomDetailDto
        {
            Id = room.Id,
            Name = room.Name,
            Slug = room.Slug,
            CreatedAt = room.CreatedAt,
            MessageCount = await _db.Messages.CountAsync(m => m.RoomId == room.Id, ct),
            MembersCount = await _db.Rooms.AsNoTracking()
                .Where(r => r.Id == room.Id)
                .Select(r => r.Members.Count)
                .FirstAsync(ct),
            RecentMessages = recent,
        };
    }

    public async Task<string?> JoinAsync(long userId, string slug, CancellationToken ct)
    {
        // Non-members of a private/direct room get null (=> 404) instead of joining.
        var accessible = await _access.GetAccessibleRoomBySlugAsync(userId, slug, ct);
        if (accessible is null) return null;

        // Load a TRACKED copy (the access service used AsNoTracking) so the M2M add persists.
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == accessible.Id, ct)
            ?? throw new ApiErrorException(StatusCodes.Status404NotFound, "room not found");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");

        // members.add(...) is idempotent (M2M set add).
        var alreadyMember = await _db.Rooms.AsNoTracking()
            .AnyAsync(r => r.Id == room.Id && r.Members.Any(u => u.Id == userId), ct);
        if (!alreadyMember)
        {
            room.Members.Add(user);
            await _db.SaveChangesAsync(ct);
        }

        return $"joined {room.Name}";
    }
}

// ============================ MESSAGES ============================

public interface IMessagesService
{
    Task<List<MessageDto>> ListAsync(long userId, string slug, long? beforeId, CancellationToken ct);
}

public class MessagesService : IMessagesService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    public MessagesService(AppDbContext db, IRoomAccessService access)
    {
        _db = db;
        _access = access;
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
        return await MessageQueries.ProjectAsync(query, take: 30, beforeId, ct);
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
        IQueryable<Message> query, int take, long? beforeId, CancellationToken ct)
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
        return list;
    }
}