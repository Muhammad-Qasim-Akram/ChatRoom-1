using System.ComponentModel.DataAnnotations;

namespace ChatRoom.Api.Dtos;

// DTOs = the ASP.NET equivalent of DRF serializers: they define the exact JSON
// shape that crosses the API boundary, separate from the EF entities.
// Property names are PascalCase here; a global snake_case JSON policy (Program.cs)
// serializes/deserializes them as snake_case to match what Django returned.

public class RegisterRequest
{
    [Required]
    public string Username { get; set; } = "";

    [Required]
    [EmailAddress]                 // DRF maps User.email to an EmailField
    public string Email { get; set; } = "";

    [Required]
    [MinLength(6)]                 // RegisterSerializer: password min_length=6
    public string Password { get; set; } = "";

    [Required]
    public string Password2 { get; set; } = "";   // "confirm password" field
}

public class LoginRequest
{
    [Required]
    public string Username { get; set; } = "";

    [Required]
    public string Password { get; set; } = "";
}

public class RefreshRequest
{
    [Required]
    public string Refresh { get; set; } = "";     // JSON field "refresh" (SimpleJWT shape)
}

public class LogoutRequest
{
    public string? Refresh { get; set; }          // optional: revoke a specific refresh token
}

// Response body for /login and /refresh: { "access": "...", "refresh": "..." }
// (snake_case policy keeps these as-is since they are single words.)
public class TokenResponse
{
    public string Access { get; set; } = "";
    public string Refresh { get; set; } = "";
}

// Response body for /register and /profile: matches Django's UserSerializer.
public class UserResponse
{
    public long Id { get; set; }
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime DateJoined { get; set; }      // serialized as "date_joined"
}