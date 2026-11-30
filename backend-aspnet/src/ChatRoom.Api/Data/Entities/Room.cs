namespace ChatRoom.Api.Data.Entities;

// Mapped to Django's "chat_room" table (model Room).
public class Room
{
    public long Id { get; set; }            // "id"
    public string Name { get; set; } = "";  // "name" (unique)
    public string Slug { get; set; } = "";  // "slug" (unique)
    public DateTime CreatedAt { get; set; } // "created_at" (Django auto_now_add)

    // Many-to-many with User via the Django join table "chat_room_members".
    public ICollection<User> Members { get; set; } = new List<User>();
    public ICollection<Message> Messages { get; set; } = new List<Message>();          // related_name='messages'
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>(); // related_name='notifications'
}