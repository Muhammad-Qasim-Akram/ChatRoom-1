namespace ChatRoom.Api.Services;

public class AuthOptions
{
    public bool RequireVerifiedEmail { get; set; } = true;
    public string FrontendBaseUrl { get; set; } = "http://localhost:3000";
    public bool LegacyRegistrationEnabled { get; set; } = false;

    // Rate limits (per IP/account per time window)
    public RateLimitPolicy Login { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };
    public RateLimitPolicy Register { get; set; } = new() { PermitLimit = 5, WindowSeconds = 3600 };
    public RateLimitPolicy VerifyEmail { get; set; } = new() { PermitLimit = 5, WindowSeconds = 900 };
    public RateLimitPolicy ResendVerification { get; set; } = new() { PermitLimit = 1, WindowSeconds = 30 };
    public RateLimitPolicy ResendVerificationHourly { get; set; } = new() { PermitLimit = 5, WindowSeconds = 3600 };
    public RateLimitPolicy ForgotPassword { get; set; } = new() { PermitLimit = 1, WindowSeconds = 60 };
    public RateLimitPolicy ForgotPasswordHourly { get; set; } = new() { PermitLimit = 5, WindowSeconds = 3600 };
    public RateLimitPolicy ResetPassword { get; set; } = new() { PermitLimit = 5, WindowSeconds = 900 };
    public RateLimitPolicy UsernameAvailable { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };
    public RateLimitPolicy ChangePassword { get; set; } = new() { PermitLimit = 5, WindowSeconds = 900 };
}

public class SignupOptions
{
    public int LinkTtlMinutes { get; set; } = 30;
    public int MaxRequestsPerEmailPerDay { get; set; } = 4;
    public int ResendCooldownSeconds { get; set; } = 30;
    public int MaxRequestsPerIpPerDay { get; set; } = 40;
    public int MaxDistinctEmailsPerIpPerHour { get; set; } = 10;
}

public class PasswordResetOptions
{
    public int CooldownSeconds { get; set; } = 60;
    public int MaxRequestsPerEmailPerDay { get; set; } = 5;
}

// Step 3 review: room capacity + per-user rate limits for join/discover/mark-read.
public class RoomsOptions
{
    public int MaxMembersPerRoom { get; set; } = 200;
    public RateLimitPolicy Join { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };
    public RateLimitPolicy Discover { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };
    public RateLimitPolicy MarkRead { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60 };
}

public class RateLimitPolicy
{
    public int PermitLimit { get; set; } = 10;
    public int WindowSeconds { get; set; } = 60;
}