using ChatRoom.Api.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Threading.Channels;

namespace ChatRoom.Api.BackgroundServices;

public sealed class EmailQueueItem
{
    public string ToEmail { get; init; } = "";
    public string Subject { get; init; } = "";
    public string HtmlBody { get; init; } = "";
    public string TextBody { get; init; } = "";
    public int Attempt { get; init; } = 0;
    public DateTime EnqueuedAt { get; init; } = DateTime.UtcNow;
}

public interface IEmailQueue
{
    ValueTask EnqueueAsync(EmailQueueItem item, CancellationToken ct);
    ChannelReader<EmailQueueItem> Reader { get; }
}

public class ChannelEmailQueue : IEmailQueue
{
    private readonly Channel<EmailQueueItem> _channel;

    public ChannelEmailQueue()
    {
        _channel = Channel.CreateUnbounded<EmailQueueItem>();
    }

    public ValueTask EnqueueAsync(EmailQueueItem item, CancellationToken ct)
        => _channel.Writer.WriteAsync(item, ct);

    public ChannelReader<EmailQueueItem> Reader => _channel.Reader;
}

public class EmailBackgroundService : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private const int MaxRetries = 3;

    private readonly IEmailQueue _queue;
    private readonly IEmailSender _sender;
    private readonly ILogger<EmailBackgroundService> _logger;

    public EmailBackgroundService(IEmailQueue queue, IEmailSender sender, ILogger<EmailBackgroundService> logger)
    {
        _queue = queue;
        _sender = sender;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await _sender.SendAsync(item.ToEmail, item.Subject, item.HtmlBody, item.TextBody, stoppingToken);
                _logger.LogInformation("Email sent successfully to {Email}", item.ToEmail);
            }
            catch (Exception ex) when (item.Attempt < MaxRetries)
            {
                _logger.LogWarning(ex, "Email send failed (attempt {Attempt}/{MaxRetries}) for {Email}, will retry",
                    item.Attempt + 1, MaxRetries, item.ToEmail);

                var retryItem = new EmailQueueItem
                {
                    ToEmail = item.ToEmail,
                    Subject = item.Subject,
                    HtmlBody = item.HtmlBody,
                    TextBody = item.TextBody,
                    Attempt = item.Attempt + 1,
                    EnqueuedAt = item.EnqueuedAt,
                };

                await Task.Delay(RetryDelay, stoppingToken);
                await _queue.EnqueueAsync(retryItem, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Email send failed permanently after {MaxRetries} attempts for {Email}",
                    MaxRetries, item.ToEmail);
            }
        }
    }
}