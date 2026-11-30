using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using ChatRoom.Api.Data.Entities;

namespace ChatRoom.Api.Security;

// Custom password hasher.
//
// Django's default hasher is PBKDF2-HMAC-SHA256 and stores strings like:
//   pbkdf2_sha256$<iterations>$<salt>$<base64(derivedKey)>
// This hasher can VERIFY those existing hashes so Django users can log in
// without a password reset. New passwords are hashed with ASP.NET Core Identity's
// default format, and any still-Django hash is rehashed on the next successful
// login (NeedsRehash == true -> the caller saves the new hash).
public class DjangoPasswordHasher : IPasswordHasher<User>
{
    private const string DjangoPrefix = "pbkdf2_sha256$";
    private readonly PasswordHasher<User> _inner = new();

    public string HashPassword(User user, string password)
    {
        // New hashes use the ASP.NET Core Identity format (PBKDF2, versioned).
        return _inner.HashPassword(user, password);
    }

    public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
    {
        if (hashedPassword.StartsWith(DjangoPrefix, StringComparison.Ordinal))
        {
            return VerifyDjango(hashedPassword, providedPassword)
                ? PasswordVerificationResult.Success
                : PasswordVerificationResult.Failed;
        }

        // Not a Django hash -> fall back to the standard Identity verifier.
        return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }

    // Returns true when the hash is still in Django's format and should be upgraded.
    public bool NeedsRehash(string hashedPassword) =>
        hashedPassword.StartsWith(DjangoPrefix, StringComparison.Ordinal);

    private static bool VerifyDjango(string stored, string providedPassword)
    {
        // Format: pbkdf2_sha256$iterations$salt$base64
        var parts = stored.Split('$');
        if (parts.Length != 4) return false;
        if (!int.TryParse(parts[1], out var iterations) || iterations <= 0) return false;

        var salt = parts[2];
        string expectedB64 = parts[3];

        byte[] expected;
        try { expected = Convert.FromBase64String(expectedB64); }
        catch (FormatException) { return false; }

        // Rfc2898DeriveBytes.Pbkdf2 is .NET's PBKDF2 (Django uses hashlib.pbkdf2_hmac).
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
            password: providedPassword,
            salt: System.Text.Encoding.UTF8.GetBytes(salt),
            iterations: iterations,
            hashAlgorithm: HashAlgorithmName.SHA256,
            outputLength: expected.Length);

        // Constant-time comparison to avoid timing attacks.
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}