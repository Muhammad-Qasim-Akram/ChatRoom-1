using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ChatRoom.Api.Services;

public interface IAuthService
{
    Task<UserResponse> RegisterAsync(RegisterRequest request, CancellationToken ct);
    Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<TokenResponse> RefreshAsync(RefreshRequest request, CancellationToken ct);
    Task LogoutAsync(LogoutRequest request, CancellationToken ct);
    Task<UserResponse> GetProfileAsync(long userId, CancellationToken ct);
}

// All auth business logic lives here (not in the controller).
public class AuthService : IAuthService
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly ITokenService _tokens;

    public AuthService(AppDbContext db, IPasswordHasher<User> hasher, ITokenService tokens)
    {
        _db = db;
        _hasher = hasher;
        _tokens = tokens;
    }

    public async Task<UserResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        // Cross-field checks mirror RegisterSerializer.validate().
        if (request.Password != request.Password2)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "passwords dont match bro" }
            });

        var usernameTaken = await _db.Users.AnyAsync(u => u.Username == request.Username, ct);
        if (usernameTaken)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["username"] = new[] { "this username is already taken" }
            });

        var user = new User
        {
            Username = request.Username,
            Email = request.Email,
            Password = _hasher.HashPassword(null!, request.Password), // hash new password
            IsActive = true,
            DateJoined = DateTime.UtcNow,
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);

        // Replaces Django's post_save signal that auto-created a UserProfile.
        _db.UserProfiles.Add(new UserProfile { UserId = user.Id, LastSeen = DateTime.UtcNow });
        await _db.SaveChangesAsync(ct);

        return ToResponse(user);
    }

    public async Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == request.Username, ct);

        // Same message SimpleJWT returns for bad credentials / inactive user.
        if (user is null || !user.IsActive ||
            _hasher.VerifyHashedPassword(user, user.Password, request.Password) == PasswordVerificationResult.Failed)
        {
            throw new UnauthorizedException("No active account found with the given credentials");
        }

        // Upgrade legacy Django hashes to the new format on successful login.
        if (_hasher is DjangoPasswordHasher dh && dh.NeedsRehash(user.Password))
        {
            user.Password = _hasher.HashPassword(user, request.Password);
        }

        user.LastLogin = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await _tokens.IssueRefreshAsync(user, ct);
    }

    public Task<TokenResponse> RefreshAsync(RefreshRequest request, CancellationToken ct)
        => _tokens.RotateAsync(request.Refresh, ct);

    public Task LogoutAsync(LogoutRequest request, CancellationToken ct)
    {
        // Revoke the provided refresh token if present (logout is additive; Django had none).
        return string.IsNullOrWhiteSpace(request.Refresh)
            ? Task.CompletedTask
            : _tokens.RevokeAsync(request.Refresh!, ct);
    }

    public async Task<UserResponse> GetProfileAsync(long userId, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");
        return ToResponse(user);
    }

    private static UserResponse ToResponse(User u) => new()
    {
        Id = u.Id,
        Username = u.Username,
        Email = u.Email,
        DateJoined = u.DateJoined,
    };
}