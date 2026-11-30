using ChatRoom.Api.Services;
using Xunit;

namespace ChatRoom.Tests;

public class SlugifyTests
{
    [Theory]
    [InlineData("General", "general")]
    [InlineData("Hello World!", "hello-world")]
    [InlineData("  My Room  ", "my-room")]
    [InlineData("Café Déjà", "cafe-deja")]
    [InlineData("a---b", "a-b")]
    [InlineData("Room_1", "room_1")]
    [InlineData("Hello   World", "hello-world")]
    public void Matches_Django_Slugify(string input, string expected)
        => Assert.Equal(expected, Slugify.SlugifyString(input));
}