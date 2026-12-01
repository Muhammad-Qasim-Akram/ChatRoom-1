namespace ChatRoom.Api.Data.Entities;

// Room type constants (stored as strings to match a plain varchar column).
public static class RoomTypes
{
    public const string Public = "public";
    public const string Private = "private";
    public const string Direct = "direct";
}

// Mapped to Django's "chat_room" table (model Room).
public class Room
{
    public long Id { get; set; }            // "id"
    public string Name { get; set; } = "";  // "name" (unique)
    public string Slug { get; set; } = "";  // "slug" (unique)
    public DateTime CreatedAt { get; set; } // "created_at" (Django auto_now_add)

    // "room_type": public | private | direct. DB default is 'public' (old rows/old code keep working).
    public string RoomType { get; set; } = RoomTypes.Public;

    // "pair_key": only for direct rooms -> "<smallerUserId>:<largerUserId>".
    // Unique (filtered to direct) so there is at most one direct room per pair.
    public string? PairKey { get; set; }

    // "created_by": the user who created the room (only they can add members). Nullable for old rows.
    public long? CreatedBy { get; set; }

    // Many-to-many with User via the Django join table "chat_room_members".
    public ICollection<User> Members { get; set; } = new List<User>();
    public ICollection<Message> Messages { get; set; } = new List<Message>();          // related_name='messages'
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>(); // related_name='notifications'
}