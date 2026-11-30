using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.Services;

// ============================ ROOMS ============================

public interface IRoomsService
{
    Task<List<RoomDto>> ListAsync(CancellationToken ct);
    Task<RoomDto> CreateAsync(string name, long userId, CancellationToken ct);
    Task<RoomDetailDto?> GetBySlugAsync(string slug, CancellationToken ct);
    Task<string?> JoinAsync(string slug, long userId, CancellationToken ct); // null => room not found
}

public class RoomsService : IRoomsService
{
    private readonly AppDbContext _db;
    public RoomsService(AppDbContext db) => _db = db;

    public async Task<List<RoomDto>> ListAsync(CancellationToken ct)
    {
        // ordering = ['name'] (Django Room.Meta). Counts computed inline.
        return await _db.Rooms.AsNoTracking()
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

    public async Task<RoomDetailDto?> GetBySlugAsync(string slug, CancellationToken ct)
    {
        var room = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Slug == slug, ct);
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

    public async Task<string?> JoinAsync(string slug, long userId, CancellationToken ct)
    {
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Slug == slug, ct);
        if (room is null) return null; // controller -> 404 { error: "room not found" }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");

        // members.add(...) is idempotent in Django (M2M set add).
        var alreadyMember = await _db.Rooms.AsNoTracking()
            .AnyAsync(r => r.Id == room.Id && r.Members.Any(u => u.Id == userId), ct);
        if (!alreadyMember)
        {
            room.Members.Add(user);
            await _db.SaveChangesAsync(ct);
        }

        return $"joined {room.Name}"; // matches JoinRoomView message
    }
}

// ============================ MESSAGES ============================

public interface IMessagesService
{
    Task<List<MessageDto>> ListAsync(string slug, long? beforeId, CancellationToken ct);
}

public class MessagesService : IMessagesService
{
    private readonly AppDbContext _db;
    public MessagesService(AppDbContext db) => _db = db;

    public Task<List<MessageDto>> ListAsync(string slug, long? beforeId, CancellationToken ct)
    {
        // Filter by room slug; Django orders by -timestamp, applies id < before, takes 30,
        // then reverses to ascending. MessageQueries does exactly that.
        var query = _db.Messages.AsNoTracking().Where(m => m.Room.Slug == slug);
        return MessageQueries.ProjectAsync(query, take: 30, beforeId, ct);
    }
}

// ============================ REACTIONS ============================

public interface IReactionsService
{
    // Returns (statusCode, body) so the controller can emit 201 (added) or 200 (removed).
    Task<(int Status, object Body)> ToggleAsync(long messageId, long userId, string? emoji, CancellationToken ct);
}

public class ReactionsService : IReactionsService
{
    private readonly AppDbContext _db;
    public ReactionsService(AppDbContext db) => _db = db;

    public async Task<(int Status, object Body)> ToggleAsync(long messageId, long userId, string? emoji, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(emoji))
            throw new ApiErrorException(StatusCodes.Status400BadRequest, "emoji is required");

        var message = await _db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct);
        if (message is null)
            throw new ApiErrorException(StatusCodes.Status404NotFound, "message not found");

        // get_or_create + delete-if-exists == toggle.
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

    public async Task<List<NotificationDto>> ListUnreadAsync(long userId, CancellationToken ct)
    {
        // recipient = user, is_read = false, ordering = ['-created_at'].
        return await _db.Notifications.AsNoTracking()
            .Where(n => n.RecipientId == userId && !n.IsRead)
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
        // Single UPDATE ... SET is_read = true (Django .update(is_read=True)).
        await _db.Notifications
            .Where(n => n.RecipientId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
    }

    public Task<int> UnreadCountAsync(long userId, CancellationToken ct)
        => _db.Notifications.CountAsync(n => n.RecipientId == userId && !n.IsRead, ct);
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

        // Only the owner may edit (UserProfileView.update -> 403 "not your profile").
        if (p.UserId != userId)
            throw new ApiErrorException(StatusCodes.Status403Forbidden, "not your profile");

        // PATCH/PUT semantics: only apply provided fields.
        if (req.Bio is not null) p.Bio = req.Bio;
        if (req.AvatarUrl is not null) p.AvatarUrl = req.AvatarUrl;
        p.LastSeen = DateTime.UtcNow; // auto_now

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
// Used by both the room-detail view (last 50) and the messages endpoint (last 30).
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

        list.Reverse(); // ascending, oldest -> newest (matches reversed(list(queryset)))
        return list;
    }
}