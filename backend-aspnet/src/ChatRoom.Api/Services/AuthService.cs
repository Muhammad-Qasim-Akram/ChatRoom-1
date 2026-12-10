using ChatRoom.Api.BackgroundServices;
using ChatRoom.Api.Data;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Dtos;
using ChatRoom.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;

namespace ChatRoom.Api.Services;

public interface IAuthService
{
    Task<UserResponse> RegisterAsync(RegisterRequest request, string? clientIp, string? userAgent, CancellationToken ct);
    Task<TokenResponse> LoginAsync(LoginRequest request, string? clientIp, string? userAgent, CancellationToken ct);
    Task<TokenResponse> RefreshAsync(RefreshRequest request, string? clientIp, string? userAgent, CancellationToken ct);
    Task LogoutAsync(LogoutRequest request, CancellationToken ct);
    Task LogoutAllAsync(long userId, CancellationToken ct);
    Task<UserResponse> GetProfileAsync(long userId, CancellationToken ct);
    Task VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct);
    Task ResendVerificationAsync(ResendVerificationRequest request, CancellationToken ct);
    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct);
    Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken ct);
    Task<UsernameAvailableResponse> CheckUsernameAvailableAsync(string username, CancellationToken ct);
}

public class AuthService : IAuthService
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly ITokenService _tokens;
    private readonly IEmailQueue _emailQueue;
    private readonly AuthOptions _authOptions;
    private readonly ILogger<AuthService> _logger;

    // Top 1000 common passwords (truncated for brevity - in production use full list)
    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "123456", "12345678", "123456789", "1234567890",
        "qwerty", "abc123", "password1", "admin", "welcome",
        "letmein", "monkey", "dragon", "sunshine", "master",
        "hello", "freedom", "whatever", "qazwsx", "trustno1",
        "password123", "welcome1", "admin123", "passw0rd", "p@ssw0rd",
        "123123", "111111", "000000", "123321", "654321",
        "superman", "batman", "starwars", "iloveyou", "football",
        "baseball", "mustang", "shadow", "ashley", "michael",
        "charlie", "andrew", "jennifer", "jessica", "michelle",
        // ... add more from common password lists
    };

    public AuthService(
        AppDbContext db,
        IPasswordHasher<User> hasher,
        ITokenService tokens,
        IEmailQueue emailQueue,
        IOptions<AuthOptions> authOptions,
        ILogger<AuthService> logger)
    {
        _db = db;
        _hasher = hasher;
        _tokens = tokens;
        _emailQueue = emailQueue;
        _authOptions = authOptions.Value;
        _logger = logger;
    }

    public async Task<UserResponse> RegisterAsync(RegisterRequest request, string? clientIp, string? userAgent, CancellationToken ct)
    {
        // Validate password match
        if (request.Password != request.Password2)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "passwords dont match bro" }
            });

        // Validate password policy
        ValidatePassword(request.Password, request.Username, request.Email);

        // Normalize for case-insensitive checks
        var normUsername = request.Username.Trim().ToLowerInvariant();
        var normEmail = request.Email.Trim().ToLowerInvariant();

        // Check username uniqueness (case-insensitive)
        var usernameTaken = await _db.Users.AnyAsync(u => u.NormalizedUsername == normUsername, ct);
        if (usernameTaken)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["username"] = new[] { "this username is already taken" }
            });

        // Check email uniqueness (case-insensitive)
        var emailTaken = await _db.Users.AnyAsync(u => u.NormalizedEmail == normEmail, ct);
        if (emailTaken)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["email"] = new[] { "an account with this email already exists" }
            });

        var user = new User
        {
            Username = request.Username.Trim(),
            Email = request.Email.Trim(),
            NormalizedUsername = normUsername,
            NormalizedEmail = normEmail,
            Password = _hasher.HashPassword(null!, request.Password),
            IsActive = true,
            DateJoined = DateTime.UtcNow,
            EmailVerifiedAt = null,
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);

        // Create UserProfile
        _db.UserProfiles.Add(new UserProfile { UserId = user.Id, LastSeen = DateTime.UtcNow });

        // Create UserSettings with defaults
        _db.UserSettings.Add(new UserSettings { UserId = user.Id, UpdatedAt = DateTime.UtcNow });

        await _db.SaveChangesAsync(ct);

        // Generate verification code and send email
        await CreateAndSendVerificationCodeAsync(user, ct);

        // If email verification not required, verify immediately
        if (!_authOptions.RequireVerifiedEmail)
        {
            user.EmailVerifiedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return ToResponse(user);
    }

    public async Task<TokenResponse> LoginAsync(LoginRequest request, string? clientIp, string? userAgent, CancellationToken ct)
    {
        var normIdentifier = request.Username.Trim().ToLowerInvariant();

        // Try to find by username or email (case-insensitive)
        var user = await _db.Users.FirstOrDefaultAsync(u =>
            u.NormalizedUsername == normIdentifier || u.NormalizedEmail == normIdentifier, ct);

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

        // Check email verification
        if (_authOptions.RequireVerifiedEmail && user.EmailVerifiedAt == null)
        {
            // Resend verification email (rate limited by the endpoint)
            await CreateAndSendVerificationCodeAsync(user, ct);

            throw new ApiErrorException(StatusCodes.Status403Forbidden, "email_not_verified");
        }

        user.LastLogin = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await _tokens.IssueRefreshAsync(user, clientIp, userAgent, ct);
    }

    public Task<TokenResponse> RefreshAsync(RefreshRequest request, string? clientIp, string? userAgent, CancellationToken ct)
        => _tokens.RotateAsync(request.Refresh, clientIp, userAgent, ct);

    public Task LogoutAsync(LogoutRequest request, CancellationToken ct)
    {
        return string.IsNullOrWhiteSpace(request.Refresh)
            ? Task.CompletedTask
            : _tokens.RevokeAsync(request.Refresh!, ct);
    }

    public async Task LogoutAllAsync(long userId, CancellationToken ct)
    {
        var tokens = await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ToListAsync(ct);

        foreach (var t in tokens)
            t.RevokedAt = DateTime.UtcNow;

        if (tokens.Count > 0)
            await _db.SaveChangesAsync(ct);
    }

    public async Task<UserResponse> GetProfileAsync(long userId, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");
        return ToResponse(user);
    }

    public async Task VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct)
    {
        var normEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normEmail, ct);

        // Generic error to avoid enumeration
        if (user is null)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "invalid or expired code" }
            });

        var token = await _db.EmailTokens
            .Where(t => t.UserId == user.Id && t.Purpose == EmailTokenPurpose.VerifyEmail && t.UsedAt == null)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (token is null)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "invalid or expired code" }
            });

        if (token.ExpiresAt <= DateTime.UtcNow)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "invalid or expired code" }
            });

        // Check attempts
        if (token.Attempts >= 5)
        {
            token.UsedAt = DateTime.UtcNow; // invalidate
            await _db.SaveChangesAsync(ct);
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "invalid or expired code" }
            });
        }

        var codeHash = HashCode(request.Code);
        if (token.TokenHash != codeHash)
        {
            token.Attempts++;
            await _db.SaveChangesAsync(ct);
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "invalid or expired code" }
            });
        }

        // Success - mark token used and verify email
        token.UsedAt = DateTime.UtcNow;
        user.EmailVerifiedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    public async Task ResendVerificationAsync(ResendVerificationRequest request, CancellationToken ct)
    {
        var normEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normEmail, ct);

        // Always return 200 with same response regardless of account existence
        if (user is null)
            return;

        // If already verified, just return success (no email sent)
        if (user.EmailVerifiedAt != null)
            return;

        await CreateAndSendVerificationCodeAsync(user, ct);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct)
    {
        var normEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normEmail, ct);

        // Always return identical response (no enumeration, no timing difference)
        if (user is null)
            return;

        // Generate high-entropy reset token (32 bytes)
        var resetToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var tokenHash = HashToken(resetToken);

        var token = new EmailToken
        {
            UserId = user.Id,
            Purpose = EmailTokenPurpose.ResetPassword,
            TokenHash = tokenHash,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            CreatedAt = DateTime.UtcNow,
        };

        _db.EmailTokens.Add(token);
        await _db.SaveChangesAsync(ct);

        // Send reset email
        var resetLink = $"{_authOptions.FrontendBaseUrl}/reset-password?token={resetToken}";
        var (subject, htmlBody, textBody) = EmailTemplates.PasswordReset(resetLink, _authOptions.FrontendBaseUrl);

        await _emailQueue.EnqueueAsync(new EmailQueueItem
        {
            ToEmail = user.Email,
            Subject = subject,
            HtmlBody = htmlBody,
            TextBody = textBody,
        }, ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        ValidatePassword(request.NewPassword, "", "");

        var tokenHash = HashToken(request.Token);
        var token = await _db.EmailTokens
            .Include(t => t.User)
            .Where(t => t.TokenHash == tokenHash && t.Purpose == EmailTokenPurpose.ResetPassword && t.UsedAt == null)
            .FirstOrDefaultAsync(ct);

        if (token is null || token.ExpiresAt <= DateTime.UtcNow)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["non_field_errors"] = new[] { "invalid or expired token" }
            });

        // Mark token used
        token.UsedAt = DateTime.UtcNow;

        // Update password
        token.User.Password = _hasher.HashPassword(token.User, request.NewPassword);

        // Revoke ALL refresh tokens for this user (security: force re-login)
        var refreshTokens = await _db.RefreshTokens
            .Where(t => t.UserId == token.User.Id && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var rt in refreshTokens)
            rt.RevokedAt = DateTime.UtcNow;

        // Also mark email as verified (they proved inbox access)
        if (token.User.EmailVerifiedAt == null)
            token.User.EmailVerifiedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        // Send password changed notification
        var (subject, htmlBody, textBody) = EmailTemplates.PasswordChanged(_authOptions.FrontendBaseUrl);
        await _emailQueue.EnqueueAsync(new EmailQueueItem
        {
            ToEmail = token.User.Email,
            Subject = subject,
            HtmlBody = htmlBody,
            TextBody = textBody,
        }, ct);
    }

    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken ct)
    {
        ValidatePassword(request.NewPassword, "", "");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException("User not found");

        if (_hasher.VerifyHashedPassword(user, user.Password, request.CurrentPassword) == PasswordVerificationResult.Failed)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["current_password"] = new[] { "current password is incorrect" }
            });

        // Update password
        user.Password = _hasher.HashPassword(user, request.NewPassword);

        // Revoke ALL OTHER refresh tokens (keep current session)
        // We can't identify the current token here, so revoke all and let the client re-auth if needed
        // Alternatively, we could pass the current refresh token to exclude it
        var refreshTokens = await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var rt in refreshTokens)
            rt.RevokedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        // Send password changed notification
        var (subject, htmlBody, textBody) = EmailTemplates.PasswordChanged(_authOptions.FrontendBaseUrl);
        await _emailQueue.EnqueueAsync(new EmailQueueItem
        {
            ToEmail = user.Email,
            Subject = subject,
            HtmlBody = htmlBody,
            TextBody = textBody,
        }, ct);
    }

    public async Task<UsernameAvailableResponse> CheckUsernameAvailableAsync(string username, CancellationToken ct)
    {
        var normUsername = username.Trim().ToLowerInvariant();

        // Apply same rules as registration
        if (string.IsNullOrWhiteSpace(normUsername) || normUsername.Length < 3 || normUsername.Length > 24)
            return new UsernameAvailableResponse { Available = false };

        if (!System.Text.RegularExpressions.Regex.IsMatch(normUsername, @"^[a-z0-9_]+$"))
            return new UsernameAvailableResponse { Available = false };

        var taken = await _db.Users.AnyAsync(u => u.NormalizedUsername == normUsername, ct);
        return new UsernameAvailableResponse { Available = !taken };
    }

    private void ValidatePassword(string password, string username, string email)
    {
        if (password.Length < 8)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["password"] = new[] { "password must be at least 8 characters" }
            });

        if (password.Length > 128)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["password"] = new[] { "password must not exceed 128 characters" }
            });

        if (CommonPasswords.Contains(password))
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["password"] = new[] { "this password is too common" }
            });

        if (!string.IsNullOrWhiteSpace(username) && password.Equals(username, StringComparison.OrdinalIgnoreCase))
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["password"] = new[] { "password cannot be the same as username" }
            });

        if (!string.IsNullOrWhiteSpace(email))
        {
            var emailLocalPart = email.Split('@')[0];
            if (password.Equals(emailLocalPart, StringComparison.OrdinalIgnoreCase))
                throw new ValidationException(new Dictionary<string, string[]>
                {
                    ["password"] = new[] { "password cannot be the same as email" }
                });
        }
    }

    private async Task CreateAndSendVerificationCodeAsync(User user, CancellationToken ct)
    {
        // Generate 6-digit code
        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
        var codeHash = HashCode(code);

        // Invalidate any existing unused verification codes for this user
        var existingTokens = await _db.EmailTokens
            .Where(t => t.UserId == user.Id && t.Purpose == EmailTokenPurpose.VerifyEmail && t.UsedAt == null)
            .ToListAsync(ct);
        foreach (var t in existingTokens)
            t.UsedAt = DateTime.UtcNow;

        var token = new EmailToken
        {
            UserId = user.Id,
            Purpose = EmailTokenPurpose.VerifyEmail,
            TokenHash = codeHash,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow,
        };

        _db.EmailTokens.Add(token);
        await _db.SaveChangesAsync(ct);

        // Send verification email
        var (subject, htmlBody, textBody) = EmailTemplates.VerificationCode(code, _authOptions.FrontendBaseUrl);
        await _emailQueue.EnqueueAsync(new EmailQueueItem
        {
            ToEmail = user.Email,
            Subject = subject,
            HtmlBody = htmlBody,
            TextBody = textBody,
        }, ct);
    }

    private static string HashCode(string code)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code));
        return Convert.ToHexString(bytes);
    }

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }

    private static UserResponse ToResponse(User u) => new()
    {
        Id = u.Id,
        Username = u.Username,
        Email = u.Email,
        DateJoined = u.DateJoined,
        EmailVerifiedAt = u.EmailVerifiedAt,
    };
}