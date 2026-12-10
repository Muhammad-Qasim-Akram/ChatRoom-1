namespace ChatRoom.Api.Data.Entities;

public enum EmailTokenPurpose
{
    VerifyEmail = 1,
    ResetPassword = 2,
}

public class EmailToken
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public EmailTokenPurpose Purpose { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }

    public User User { get; set; } = null!;
}