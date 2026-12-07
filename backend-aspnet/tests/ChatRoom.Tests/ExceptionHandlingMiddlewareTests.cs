using Amazon.S3;
using ChatRoom.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChatRoom.Tests;

public class ExceptionHandlingMiddlewareTests
{
    [Fact]
    public async Task StorageFailure_Returns503WithoutProviderDetails()
    {
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new AmazonS3Exception("Access Denied"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal("60", context.Response.Headers["Retry-After"]);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains("temporarily unavailable", body);
        Assert.DoesNotContain("Access Denied", body);
    }
}
