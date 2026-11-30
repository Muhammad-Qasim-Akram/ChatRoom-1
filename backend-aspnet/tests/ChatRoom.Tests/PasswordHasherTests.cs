using System.Security.Cryptography;
using System.Text;
using ChatRoom.Api.Data.Entities;
using ChatRoom.Api.Security;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace ChatRoom.Tests;

public class PasswordHasherTests
{
    // Builds a hash in Django's exact stored format: pbkdf2_sha256$iter$salt$b64.
    private static string DjangoHash(string password, int iterations = 180_000, string salt = "abcd1234")
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(
            password, Encoding.UTF8.GetBytes(salt), iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2_sha256${iterations}${salt}${Convert.ToBase64String(key)}";
    }

    [Fact]
    public void Verifies_Correct_Django_Password()
    {
        var hasher = new DjangoPasswordHasher();
        var hash = DjangoHash("s3cret");

        var result = hasher.VerifyHashedPassword(new User(), hash, "s3cret");

        Assert.Equal(PasswordVerificationResult.Success, result);
    }

    [Fact]
    public void Rejects_Wrong_Django_Password()
    {
        var hasher = new DjangoPasswordHasher();
        var hash = DjangoHash("s3cret");

        var result = hasher.VerifyHashedPassword(new User(), hash, "wrong");

        Assert.Equal(PasswordVerificationResult.Failed, result);
    }

    [Fact]
    public void Flags_Django_Hash_For_Rehash_But_Not_Identity_Hash()
    {
        var hasher = new DjangoPasswordHasher();

        Assert.True(hasher.NeedsRehash(DjangoHash("x")));
        Assert.False(hasher.NeedsRehash(hasher.HashPassword(new User(), "x")));
    }

    [Fact]
    public void New_Identity_Hash_Verifies()
    {
        var hasher = new DjangoPasswordHasher();
        var hash = hasher.HashPassword(new User(), "brandnew");

        var result = hasher.VerifyHashedPassword(new User(), hash, "brandnew");

        Assert.Equal(PasswordVerificationResult.Success, result);
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(new User(), hash, "nope"));
    }
}