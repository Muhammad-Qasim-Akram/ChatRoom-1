using Amazon.S3;
using ChatRoom.Api.Middleware;
using ChatRoom.Api.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ChatRoom.Tests;

public class ExceptionHandlingMiddlewareTests
{
    [Fact]
    public async Task StorageFailure_Returns503WithoutProviderDetails()
    {
        var logger = new CapturingLogger<ExceptionHandlingMiddleware>();
        var error = new AmazonS3Exception("Access Denied")
        {
            ErrorCode = "AccessDenied",
            StatusCode = System.Net.HttpStatusCode.Forbidden,
            RequestId = "test-request-id",
        };
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw error,
            logger,
            Options.Create(new StorageOptions { Bucket = "chatroom-buc" }));
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal("60", context.Response.Headers["Retry-After"]);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains("temporarily unavailable", body);
        Assert.DoesNotContain("Access Denied", body);
        Assert.Contains(logger.Messages, message =>
            message.Contains("storage access denied for bucket chatroom-buc: check token scope and permissions", StringComparison.Ordinal));
        Assert.Contains(logger.Messages, message =>
            message.Contains("AccessDenied", StringComparison.Ordinal) &&
            message.Contains("403", StringComparison.Ordinal) &&
            message.Contains("test-request-id", StringComparison.Ordinal));
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
