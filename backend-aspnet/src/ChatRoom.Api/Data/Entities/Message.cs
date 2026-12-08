namespace ChatRoom.Api.Data.Entities;

// Mapped to Django's "chat_message" table (model Message).
public class Message
{
    public long Id { get; set; }            // "id"
    public long RoomId { get; set; }        // "room_id" (FK -> chat_room)
    public long SenderId { get; set; }      // "sender_id" (FK -> auth_user)
    public string Content { get; set; } = ""; // "content"
    public DateTime Timestamp { get; set; } // "timestamp" (Django auto_now_add)
    public string MessageType { get; set; } = "text";
    public Guid? CallId { get; set; }

    public Room Room { get; set; } = null!;  // navigation
    public User Sender { get; set; } = null!; // navigation
    public Call? Call { get; set; }
    public ICollection<MessageReaction> Reactions { get; set; } = new List<MessageReaction>(); // related_name='reactions'
}