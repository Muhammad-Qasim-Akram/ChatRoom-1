namespace ChatRoom.Api.Data.Entities;

// Mapped to Django's "chat_userprofile" table (model UserProfile).
// One-to-one with User; Django creates it via a post_save signal on User.
// In ASP.NET we create it explicitly in the registration service (no signals).
public class UserProfile
{
    public long Id { get; set; }            // "id"
    public long UserId { get; set; }        // "user_id" (OneToOne, unique)
    public string Bio { get; set; } = "";   // "bio"
    public string AvatarUrl { get; set; } = ""; // "avatar_url"
    public bool IsOnline { get; set; }      // "is_online"
    public DateTime LastSeen { get; set; }  // "last_seen" (Django auto_now)

    public User User { get; set; } = null!; // navigation
}