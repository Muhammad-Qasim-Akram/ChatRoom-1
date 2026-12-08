using ChatRoom.Api.Services;
using Microsoft.Extensions.Options;

namespace ChatRoom.Api.BackgroundServices;

public sealed class CallReconcilerService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<CallsOptions> _options;
    private readonly ILogger<CallReconcilerService> _logger;

    public CallReconcilerService(
        IServiceScopeFactory scopeFactory,
        IOptions<CallsOptions> options,
        ILogger<CallReconcilerService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.Value.ReconcileIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken);
                await using var scope = _scopeFactory.CreateAsyncScope();
                var calls = scope.ServiceProvider.GetRequiredService<ICallsService>();
                await calls.ReconcileAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Call reconciliation failed");
            }
        }
    }
}
