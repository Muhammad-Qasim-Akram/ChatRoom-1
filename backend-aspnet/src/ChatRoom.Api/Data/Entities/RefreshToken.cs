namespace ChatRoom.Api.Data.Entities;

// NEW table (not in Django) -> "refresh_tokens".
// Backs refresh-token rotation + revocation + reuse detection (see MIGRATION_PLAN §4.1).
// We store only a SHA-256 hash of the token, never the raw token.
public class RefreshToken
{
    public long Id { get; set; }                 // "id"
    public long UserId { get; set; }             // "user_id" (FK -> auth_user)
    public string TokenHash { get; set; } = "";  // "token_hash" (SHA-256 hex)
    public Guid FamilyId { get; set; }           // "family_id" (all rotations of one login)
    public DateTime ExpiresAt { get; set; }      // "expires_at"
    public DateTime? RevokedAt { get; set; }     // "revoked_at" (set on revoke/rotate)
    public string? ReplacedByHash { get; set; }  // "replaced_by_hash" (audit link to successor)
    public DateTime CreatedAt { get; set; }      // "created_at"
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }

    public User User { get; set; } = null!;      // navigation
}