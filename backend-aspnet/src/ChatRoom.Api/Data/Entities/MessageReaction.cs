namespace ChatRoom.Api.Data.Entities;

// Mapped to Django's "chat_messagereaction" table (model MessageReaction).
// Django enforces unique_together = (message, user, emoji).
public class MessageReaction
{
    public long Id { get; set; }            // "id"
    public long MessageId { get; set; }     // "message_id" (FK -> chat_message)
    public long UserId { get; set; }        // "user_id" (FK -> auth_user)
    public string Emoji { get; set; } = ""; // "emoji"
    public DateTime CreatedAt { get; set; } // "created_at" (Django auto_now_add)

    public Message Message { get; set; } = null!; // navigation
    public User User { get; set; } = null!;        // navigation
}