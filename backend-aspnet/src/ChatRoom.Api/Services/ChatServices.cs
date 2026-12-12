using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Files;
using ChatRoom.Api.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;

namespace ChatRoom.Api.Services;

// ============================ PRIVACY POLICY ============================

public interface IPrivacyPolicy
{
    // Returns true if viewer can see target in search results
    Task<bool> CanFindInSearchAsync(long viewerId, long targetId, string query, CancellationToken ct);
    // Returns true if viewer can add target to a group
    Task<bool> CanAddToGroupAsync(long viewerId, long targetId, CancellationToken ct);
    // Returns true if direct room creation is allowed (message approval)
    Task<bool> CanCreateDirectRoomAsync(long viewerId, long targetId, CancellationToken ct);
    // Returns true if viewer can see target's online status
    Task<bool> CanSeeOnlineAsync(long viewerId, long targetId, CancellationToken ct);
    // Returns true if viewer is a contact of target (share a direct room)
    Task<bool> AreContactsAsync(long userId1, long userId2, CancellationToken ct);
}

public class PrivacyPolicy : IPrivacyPolicy
{
    private readonly AppDbContext _db;
    public PrivacyPolicy(AppDbContext db) => _db = db;

    public async Task<bool> AreContactsAsync(long userId1, long userId2, CancellationToken ct)
    {
        // Two users are contacts if they share a direct room
        return await _db.Rooms.AsNoTracking()
            .Where(r => r.RoomType == RoomTypes.Direct &&
                        r.RoomMembers.Any(m => m.UserId == userId1) &&
                        r.RoomMembers.Any(m => m.UserId == userId2))
            .AnyAsync(ct);
    }

    public async Task<bool> CanFindInSearchAsync(long viewerId, long targetId, string query, CancellationToken ct)
    {
        if (viewerId == targetId) return false; // exclude self

        var target = await _db.Users.AsNoTracking()
            .Include(u => u.Settings)
            .FirstOrDefaultAsync(u => u.Id == targetId, ct);
        if (target is null) return false;

        var settings = target.Settings;
        var discoverable = settings?.Discoverable ?? true;

        // Exact username match always works (case-insensitive)
        if (string.Equals(target.Username, query, StringComparison.OrdinalIgnoreCase))
            return true;

        // If not discoverable, only exact username match works (handled above)
        if (!discoverable) return false;

        // Email: only exact match, case-insensitive, for discoverable users
        if (string.Equals(target.Email, query, StringComparison.OrdinalIgnoreCase))
            return true;

        // Prefix search on username only
        return target.Username.StartsWith(query, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> CanAddToGroupAsync(long viewerId, long targetId, CancellationToken ct)
    {
        if (viewerId == targetId) return false;

        var target = await _db.Users.AsNoTracking()
            .Include(u => u.Settings)
            .FirstOrDefaultAsync(u => u.Id == targetId, ct);
        if (target is null) return false;

        var settings = target.Settings;
        var addToGroups = settings?.AddToGroups ?? "contacts";

        return addToGroups switch
        {
            "everyone" => true,
            "contacts" => await AreContactsAsync(viewerId, targetId, ct),
            "nobody" => false,
            _ => false
        };
    }

    public async Task<bool> CanCreateDirectRoomAsync(long viewerId, long targetId, CancellationToken ct)
    {
        if (viewerId == targetId) return false;

        var target = await _db.Users.AsNoTracking()
            .Include(u => u.Settings)
            .FirstOrDefaultAsync(u => u.Id == targetId, ct);
        if (target is null) return false;

        var settings = target.Settings;
        var requireApproval = settings?.RequireMessageApproval ?? false;

        if (!requireApproval) return true;

        // If approval required, only contacts can create direct room
        return await AreContactsAsync(viewerId, targetId, ct);
    }

    public async Task<bool> CanSeeOnlineAsync(long viewerId, long targetId, CancellationToken ct)
    {
        if (viewerId == targetId) return true;

        var target = await _db.Users.AsNoTracking()
            .Include(u => u.Settings)
            .FirstOrDefaultAsync(u => u.Id == targetId, ct);
        if (target is null) return false;

        return target.Settings?.ShowOnline ?? true;
    }
}

// ============================ ROOMS ============================

public interface IRoomsService
{
    Task<List<RoomDto>> ListAsync(long userId, CancellationToken ct);
    Task<RoomListResponseDto> ListWithPreviewAsync(long userId, string? cursor, int limit, CancellationToken ct);
    Task<RoomDto> CreateAsync(long userId, CreateRoomRequest req, CancellationToken ct);
    Task<RoomDetailDto?> GetBySlugAsync(long userId, string slug, CancellationToken ct);
    Task<RoomDto?> UpdateAsync(long userId, string slug, UpdateRoomRequest req, CancellationToken ct);
    Task<string?> JoinAsync(long userId, string slug, CancellationToken ct); // null => room not found / not accessible
    Task<RoomListItemDto?> JoinAndGetRoomAsync(long userId, string slug, CancellationToken ct);
    Task<RoomDto> AddMembersAsync(long userId, string slug, List<string> usernames, CancellationToken ct);
    Task<RoomDto?> RemoveMemberAsync(long userId, string slug, string username, CancellationToken ct);
    Task<bool> LeaveAsync(long userId, string slug, CancellationToken ct);
    Task<bool> DeleteAsync(long userId, string slug, CancellationToken ct);
    Task<List<UserSearchResultDto>> SearchUsersAsync(long userId, string query, CancellationToken ct);
    Task<MarkReadResponseDto?> MarkReadAsync(long userId, string slug, long upToMessageId, CancellationToken ct);
    Task<DiscoverResponseDto> DiscoverAsync(long userId, string? q, string? cursor, int limit, CancellationToken ct);
    Task<RoomMembersResponseDto?> GetMembersAsync(long userId, string slug, string? cursor, int limit, CancellationToken ct);
}

public class RoomsService : IRoomsService
{
    private readonly AppDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IUserConnectionManager _userConnections;
    private readonly IPrivacyPolicy _privacy;
    public RoomsService(AppDbContext db, IRoomAccessService access, IUserConnectionManager userConnections, IPrivacyPolicy privacy)
    {
        _db = db;
        _access = access;
        _userConnections = userConnections;
        _privacy = privacy;
    }

    public async Task<List<RoomDto>> ListAsync(long userId, CancellationToken ct)
    {
        // Only rooms the user may see: public OR the user is a member.
        // For direct rooms the title is the OTHER user's name (computed per viewer).
        return await _db.Rooms.AsNoTracking()
            .Where(r => r.RoomType == RoomTypes.Public || r.RoomMembers.Any(rm => rm.UserId == userId))
            .OrderBy(r => r.Name)
            .Select(r => new RoomDto
            {
                Id = r.Id,
                Name = r.RoomType == RoomTypes.Direct
                    ? (r.RoomMembers.Where(m => m.UserId != userId).Select(m => m.User.Username).FirstOrDefault() ?? r.Name)
                    : r.Name,
                Slug = r.Slug,
                CreatedAt = r.CreatedAt,
                Type = r.RoomType,
                MessageCount = r.Messages.Count,
                MembersCount = r.RoomMembers.Count,
                Description = r.Description,
                Tags = r.Tags != null ? r.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() : new List<string>(),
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
        {
            // Enforce message approval for direct rooms
            var canCreate = await _privacy.CanCreateDirectRoomAsync(userId, others[0].Id, ct);
            if (!canCreate)
                throw new ApiErrorException(StatusCodes.Status403Forbidden, "request_required");
            return await CreateDirectAsync(userId, creator, others[0], ct);
        }

        // Otherwise a normal room; enforce "add to groups" for each member
        var added = new List<User>();
        var skipped = 0;
        foreach (var u in others)
        {
            if (await _privacy.CanAddToGroupAsync(userId, u.Id, ct))
                added.Add(u);
            else
                skipped++;
        }

        // If no members could be added and no name provided, fail
        if (added.Count == 0 && string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["name"] = new[] { "This field is required." }
            });

        // Otherwise a normal room; the user picks public or private (missing => public).
        var type = string.Equals(req.Type, RoomTypes.Private, StringComparison.OrdinalIgnoreCase)
            ? RoomTypes.Private
            : RoomTypes.Public;

        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0 && added.Count > 0)
        {
            // Generate a name from added members if not provided
            name = "Group " + string.Join(", ", added.Take(3).Select(u => u.Username));
        }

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
        foreach (var u in added) room.Members.Add(u);

        _db.Rooms.Add(room);
        await _db.SaveChangesAsync(ct);
        
        // Return neutral response - could add metadata about skipped users if needed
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
            .Select(u => new UserSearchResultDto { Id = u.Id, Username = u.Username, DisplayName = string.IsNullOrEmpty(u.DisplayName) ? u.Username : u.DisplayName, AvatarUrl = "" })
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
            .AnyAsync(r => r.Id == room.Id && r.RoomMembers.Any(u => u.UserId == userId), ct);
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
            var candidates = await _db.Users.Where(u => names.Contains(u.Username)).ToListAsync(ct);

            var added = new List<User>();
            foreach (var u in candidates)
            {
                if (await _privacy.CanAddToGroupAsync(userId, u.Id, ct))
                {
                    if (!room.RoomMembers.Any(m => m.UserId == u.Id))
                    {
                        room.Members.Add(u);
                        added.Add(u);
                    }
                }
                // Silently skip users who don't allow being added to groups
            }
            await _db.SaveChangesAsync(ct);

            // Create notification for each added user AND broadcast in real-time
            var creator = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            var creatorName = creator?.Username ?? "Someone";
            
            foreach (var u in added)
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
            foreach (var u in added)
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

            if (!room.RoomMembers.Any(m => m.UserId == userToRemove.Id))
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

            if (!room.RoomMembers.Any(m => m.UserId == userId))
                return false;

            room.Members.Remove(user);
            await _db.SaveChangesAsync(ct);

            // If creator leaves and room has no members, delete it
            if (room.CreatedBy == userId && room.RoomMembers.Count == 0)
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
            if (q.Length < 1) return new List<UserSearchResultDto>(); // minimum 1 char

            // Get candidates (username prefix match, exclude self, max 20 to filter)
            var candidates = await _db.Users.AsNoTracking()
                .Include(u => u.Settings)
                .Include(u => u.Profile)
                .Where(u => u.Id != userId && u.Username.StartsWith(q))
                .OrderBy(u => u.Username)
                .Take(20)
                .ToListAsync(ct);

            // Filter by privacy policy
            var results = new List<UserSearchResultDto>();
            foreach (var u in candidates)
            {
                if (await _privacy.CanFindInSearchAsync(userId, u.Id, q, ct))
                {
                    results.Add(new UserSearchResultDto
                    {
                        Id = u.Id,
                        Username = u.Username,
                        DisplayName = string.IsNullOrEmpty(u.DisplayName) ? u.Username : u.DisplayName,
                        AvatarUrl = u.Profile?.AvatarUrl ?? "",
                    });
                    if (results.Count >= 10) break;
                }
            }

            // Also check for exact email match (only for discoverable users)
            if (results.Count < 10 && q.Contains("@"))
            {
                var exactEmailUser = await _db.Users.AsNoTracking()
                    .Include(u => u.Settings)
                    .Include(u => u.Profile)
                    .FirstOrDefaultAsync(u => u.Id != userId && u.Email.ToLower() == q.ToLower(), ct);

                if (exactEmailUser is not null && await _privacy.CanFindInSearchAsync(userId, exactEmailUser.Id, q, ct))
                {
                    results.Add(new UserSearchResultDto
                    {
                        Id = exactEmailUser.Id,
                        Username = exactEmailUser.Username,
                        DisplayName = string.IsNullOrEmpty(exactEmailUser.DisplayName) ? exactEmailUser.Username : exactEmailUser.DisplayName,
                        AvatarUrl = exactEmailUser.Profile?.AvatarUrl ?? "",
                    });
                }
            }

            return results;
        }

    // Single-room projection (per-viewer name for direct + counts).
    private async Task<RoomDto> GetDtoByIdAsync(long userId, long roomId, CancellationToken ct)
        => await _db.Rooms.AsNoTracking().Where(r => r.Id == roomId)
            .Select(r => new RoomDto
            {
                Id = r.Id,
                Name = r.RoomType == RoomTypes.Direct
                    ? (r.RoomMembers.Where(m => m.UserId != userId).Select(m => m.User.Username).FirstOrDefault() ?? r.Name)
                    : r.Name,
                Slug = r.Slug,
                CreatedAt = r.CreatedAt,
                Type = r.RoomType,
                MessageCount = r.Messages.Count,
                MembersCount = r.RoomMembers.Count,
                Description = r.Description,
                Tags = r.Tags != null ? r.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() : new List<string>(),
            })
            .FirstAsync(ct);

    // Step 3: New methods - implemented below
    public async Task<RoomListResponseDto> ListWithPreviewAsync(long userId, string? cursor, int limit, CancellationToken ct)
    {
        throw new NotImplementedException("Part C - to be implemented");
    }

    public async Task<RoomDto?> UpdateAsync(long userId, string slug, UpdateRoomRequest req, CancellationToken ct)
    {
        throw new NotImplementedException("Part A - to be implemented");
    }

    public async Task<RoomListItemDto?> JoinAndGetRoomAsync(long userId, string slug, CancellationToken ct)
    {
        throw new NotImplementedException("Part D - to be implemented");
    }

    public async Task<MarkReadResponseDto?> MarkReadAsync(long userId, string slug, long upToMessageId, CancellationToken ct)
    {
        throw new NotImplementedException("Part B - to be implemented");
    }

    public async Task<DiscoverResponseDto> DiscoverAsync(long userId, string? q, string? cursor, int limit, CancellationToken ct)
    {
        throw new NotImplementedException("Part D - to be implemented");
    }

    public async Task<RoomMembersResponseDto?> GetMembersAsync(long userId, string slug, string? cursor, int limit, CancellationToken ct)
    {
        throw new NotImplementedException("Part E - to be implemented");
    }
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
                  || n.Room.RoomMembers.Any(u => u.UserId == userId));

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
    Task<UserProfileDto?> GetAsync(string username, long? viewerId, CancellationToken ct);
    Task<UserProfileDto?> GetMeAsync(long userId, CancellationToken ct);
    Task<UserProfileDto?> UpdateMeAsync(long userId, UpdateProfileRequest req, CancellationToken ct);
    Task<bool> DeleteAvatarAsync(long userId, CancellationToken ct);
}

public class ProfileService : IProfileService
{
    private readonly AppDbContext _db;
    private readonly IFileService _files;
    private readonly IThumbnailService _thumbnails;
    private readonly IServiceScopeFactory _scopeFactory;
    public ProfileService(AppDbContext db, IFileService files, IThumbnailService thumbnails, IServiceScopeFactory scopeFactory)
    {
        _db = db;
        _files = files;
        _thumbnails = thumbnails;
        _scopeFactory = scopeFactory;
    }

    public async Task<UserProfileDto?> GetAsync(string username, long? viewerId, CancellationToken ct)
    {
        var p = await _db.UserProfiles.AsNoTracking()
            .Include(p => p.User)
                .ThenInclude(u => u.Settings)
            .FirstOrDefaultAsync(p => p.User.Username == username, ct);
        return p is null ? null : Map(p, viewerId);
    }

    public async Task<UserProfileDto?> GetMeAsync(long userId, CancellationToken ct)
    {
        var p = await _db.UserProfiles.AsNoTracking()
            .Include(p => p.User)
                .ThenInclude(u => u.Settings)
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);
        return p is null ? null : Map(p, userId);
    }

    public async Task<UserProfileDto?> UpdateMeAsync(long userId, UpdateProfileRequest req, CancellationToken ct)
    {
        var p = await _db.UserProfiles
            .Include(p => p.User)
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (p is null) return null;

        var user = p.User;

        // Validate and update display_name
        if (req.DisplayName is not null)
        {
            var displayName = req.DisplayName.Trim();
            if (displayName.Length == 0 || displayName.Length > 40)
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["display_name"] = new[] { "display_name must be 1-40 characters" }
                });
            // Check for control characters
            if (displayName.Any(char.IsControl))
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["display_name"] = new[] { "display_name cannot contain control characters" }
                });
            user.DisplayName = displayName;
        }

        // Validate and update username
        if (req.Username is not null)
        {
            var username = req.Username.Trim().ToLowerInvariant();
            if (username.Length < 3 || username.Length > 24)
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["username"] = new[] { "username must be 3-24 characters" }
                });
            if (!username.All(c => char.IsLetterOrDigit(c) || c == '_'))
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["username"] = new[] { "username can only contain letters, numbers, and underscore" }
                });

            // Check uniqueness (case-insensitive)
            var normalized = username;
            if (await _db.Users.AnyAsync(u => u.NormalizedUsername == normalized && u.Id != userId, ct))
                throw new ApiErrorException(StatusCodes.Status409Conflict, "username_taken");

            // Check 30-day limit
            if (user.UsernameChangedAt is not null)
            {
                var daysSinceChange = (DateTime.UtcNow - user.UsernameChangedAt.Value).TotalDays;
                if (daysSinceChange < 30)
                {
                    var daysRemaining = (int)Math.Ceiling(30 - daysSinceChange);
                    throw new ValidationException(new Dictionary<string, string[]>
                    {
                        ["username"] = new[] { $"username can only be changed once every 30 days. Try again in {daysRemaining} day(s)." }
                    });
                }
            }

            user.Username = username;
            user.NormalizedUsername = normalized;
            user.UsernameChangedAt = DateTime.UtcNow;
        }

        if (req.Bio is not null)
        {
            var bio = req.Bio.Trim();
            if (bio.Length > 90)
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["bio"] = new[] { "bio must be at most 90 characters" }
                });
            p.Bio = bio;
        }

        // Handle avatar file ID
        if (req.AvatarFileId is not null)
        {
            var fileId = req.AvatarFileId.Value;
            var file = await _db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId, ct);
            if (file is null)
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["avatar_file_id"] = new[] { "file not found" }
                });

            // Verify ownership
            var upload = await _db.FileUploads.FirstOrDefaultAsync(u => u.FileId == fileId && u.UserId == userId, ct);
            if (upload is null)
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["avatar_file_id"] = new[] { "file does not belong to you" }
                });

            // Verify it's an image
            if (!file.DetectedMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["avatar_file_id"] = new[] { "file must be an image" }
                });

            // Verify size < 5MB
            if (file.Size > 5 * 1024 * 1024)
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["avatar_file_id"] = new[] { "file must be under 5 MB" }
                });

            // Decrement ref count of old avatar
            if (user.AvatarFileId is not null)
            {
                var oldFile = await _db.StoredFiles.FirstOrDefaultAsync(f => f.Id == user.AvatarFileId, ct);
                if (oldFile is not null)
                {
                    oldFile.RefCount = Math.Max(0, oldFile.RefCount - 1);
                    if (oldFile.RefCount == 0 && oldFile.ZeroSince is null)
                        oldFile.ZeroSince = DateTime.UtcNow;
                }
            }

            // Increment ref count of new avatar
            file.RefCount++;
            file.ZeroSince = null;
            user.AvatarFileId = fileId;

            // Generate thumbnail for avatar (async, non-blocking)
            _ = Task.Run(async () =>
            {
                try
                {
                    var result = await _thumbnails.GenerateAsync(file.StorageKey, file.DetectedMime, CancellationToken.None);
                    if (result is not null)
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var scopedDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        var thumbFile = new StoredFile
                        {
                            Sha256 = Convert.ToHexString(SHA256.HashData(result.Bytes)).ToLowerInvariant(),
                            Size = result.Bytes.Length,
                            DetectedMime = "image/webp",
                            StorageKey = result.StorageKey,
                            Status = StoredFileStatus.Verified,
                            RefCount = 1,
                            ZeroSince = null,
                            CreatedAt = DateTime.UtcNow,
                        };
                        scopedDb.StoredFiles.Add(thumbFile);
                        await scopedDb.SaveChangesAsync(CancellationToken.None);

                        var profile = await scopedDb.UserProfiles.FirstOrDefaultAsync(p => p.UserId == userId, CancellationToken.None);
                        if (profile is not null)
                        {
                            profile.AvatarUrl = result.StorageKey;
                            await scopedDb.SaveChangesAsync(CancellationToken.None);
                        }
                    }
                }
                catch
                {
                    // Thumbnail generation failed, ignore
                }
            });
        }

        // Handle legacy avatar_url (store in UserProfile)
        if (req.AvatarUrl is not null)
        {
            p.AvatarUrl = req.AvatarUrl;
        }

        p.LastSeen = DateTime.UtcNow;
        user.LastSeenAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        // Refresh with updated avatar URL
        var updated = await _db.UserProfiles.AsNoTracking()
            .Include(p => p.User)
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);
        return updated is null ? null : Map(updated, userId);
    }

    public async Task<bool> DeleteAvatarAsync(long userId, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.AvatarFileId is null) return false;

        var fileId = user.AvatarFileId.Value;
        var file = await _db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId, ct);
        if (file is not null)
        {
            file.RefCount = Math.Max(0, file.RefCount - 1);
            if (file.RefCount == 0 && file.ZeroSince is null)
                file.ZeroSince = DateTime.UtcNow;
        }

        user.AvatarFileId = null;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private static UserProfileDto Map(UserProfile p, long? viewerId)
    {
        var user = p.User;
        var isSelf = viewerId == user.Id;
        var settings = user.Settings;
        var showOnline = isSelf || (settings?.ShowOnline ?? true);

        // Build avatar URL from file ID
        string avatarUrl = p.AvatarUrl;
        if (user.AvatarFileId is not null)
        {
            // We'll generate a download URL for the avatar file
            // For now, keep the existing AvatarUrl as fallback
        }

        return new UserProfileDto
        {
            Username = user.Username,
            Email = isSelf ? user.Email : "",  // Never return email for other users
            DisplayName = string.IsNullOrEmpty(user.DisplayName) ? user.Username : user.DisplayName,
            Bio = p.Bio,
            AvatarUrl = avatarUrl,
            IsOnline = showOnline ? p.IsOnline : false,  // Omit if show_online is false (but always show for self)
            LastSeen = showOnline ? p.LastSeen : default, // Omit if show_online is false (but always show for self)
        };
    }
}

// ============================ SETTINGS ============================

public interface ISettingsService
{
    Task<UserSettingsDto> GetAsync(long userId, CancellationToken ct);
    Task<UserSettingsDto> UpdateAsync(long userId, UpdateSettingsRequest req, CancellationToken ct);
}

public class SettingsService : ISettingsService
{
    private readonly AppDbContext _db;
    public SettingsService(AppDbContext db) => _db = db;

    public async Task<UserSettingsDto> GetAsync(long userId, CancellationToken ct)
    {
        var settings = await _db.UserSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, ct);

        if (settings is null)
        {
            // Return defaults
            return new UserSettingsDto
            {
                Discoverable = true,
                AddToGroups = "contacts",
                RequireMessageApproval = true,
                ShowOnline = true,
                ReadReceipts = true,
                NotifySounds = true,
                NotifyDesktop = false,
                NotifyMentionsOnly = false,
                Theme = "system",
                UpdatedAt = DateTime.UtcNow,
            };
        }

        return new UserSettingsDto
        {
            Discoverable = settings.Discoverable,
            AddToGroups = settings.AddToGroups,
            RequireMessageApproval = settings.RequireMessageApproval,
            ShowOnline = settings.ShowOnline,
            ReadReceipts = settings.ReadReceipts,
            NotifySounds = settings.NotifySounds,
            NotifyDesktop = settings.NotifyDesktop,
            NotifyMentionsOnly = settings.NotifyMentionsOnly,
            Theme = settings.Theme,
            UpdatedAt = settings.UpdatedAt,
        };
    }

    public async Task<UserSettingsDto> UpdateAsync(long userId, UpdateSettingsRequest req, CancellationToken ct)
    {
        var settings = await _db.UserSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (settings is null)
        {
            settings = new UserSettings { UserId = userId };
            _db.UserSettings.Add(settings);
        }

        // Validate enum values
        if (req.AddToGroups is not null)
        {
            var valid = new[] { "everyone", "contacts", "nobody" };
            if (!valid.Contains(req.AddToGroups, StringComparer.OrdinalIgnoreCase))
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["add_to_groups"] = new[] { "invalid value" }
                });
            settings.AddToGroups = req.AddToGroups;
        }

        if (req.Theme is not null)
        {
            var valid = new[] { "system", "light", "dark" };
            if (!valid.Contains(req.Theme, StringComparer.OrdinalIgnoreCase))
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["theme"] = new[] { "invalid value" }
                });
            settings.Theme = req.Theme;
        }

        if (req.Discoverable is not null) settings.Discoverable = req.Discoverable.Value;
        if (req.RequireMessageApproval is not null) settings.RequireMessageApproval = req.RequireMessageApproval.Value;
        if (req.ShowOnline is not null) settings.ShowOnline = req.ShowOnline.Value;
        if (req.ReadReceipts is not null) settings.ReadReceipts = req.ReadReceipts.Value;
        if (req.NotifySounds is not null) settings.NotifySounds = req.NotifySounds.Value;
        if (req.NotifyDesktop is not null) settings.NotifyDesktop = req.NotifyDesktop.Value;
        if (req.NotifyMentionsOnly is not null) settings.NotifyMentionsOnly = req.NotifyMentionsOnly.Value;

        settings.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await GetAsync(userId, ct);
    }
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
