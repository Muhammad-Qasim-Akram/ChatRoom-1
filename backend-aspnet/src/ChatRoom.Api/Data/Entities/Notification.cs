namespace ChatRoom.Api.Data.Entities;

// Mapped to Django's "chat_notification" table (model Notification).
public class Notification
{
    // Django choices for notif_type (kept as a string to match the CharField column).
    public const string TypeMessage = "message";
    public const string TypeMention = "mention";
    public const string TypeReaction = "reaction";

    public long Id { get; set; }            // "id"
    public long RecipientId { get; set; }   // "recipient_id" (FK -> auth_user)
    public long SenderId { get; set; }      // "sender_id" (FK -> auth_user)
    public string NotifType { get; set; } = TypeMessage; // "notif_type"
    public string Preview { get; set; } = ""; // "preview"
    public long? RoomId { get; set; }       // "room_id" (nullable FK -> chat_room)
    public bool IsRead { get; set; }        // "is_read"
    public DateTime CreatedAt { get; set; } // "created_at" (Django auto_now_add)

    public User Recipient { get; set; } = null!; // navigation
    public User Sender { get; set; } = null!;     // navigation
    public Room? Room { get; set; }               // navigation (optional)
}