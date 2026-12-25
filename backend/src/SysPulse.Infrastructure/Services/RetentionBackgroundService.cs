using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SysPulse.Application.Commands;

namespace SysPulse.Infrastructure.Services;

/// <summary>
/// Periodically dispatches <see cref="PruneOldTelemetryCommand"/> to remove expired telemetry samples and resolved alerts.
/// </summary>
public sealed class RetentionBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly int _retentionHours;
    private readonly ILogger<RetentionBackgroundService> _logger;

    /// <summary>
    /// Creates a new retention pruning hosted service.
    /// </summary>
    public RetentionBackgroundService(
        IServiceScopeFactory scopeFactory,
        int retentionHours,
        ILogger<RetentionBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _retentionHours = Math.Clamp(retentionHours, 1, 24 * 30);
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                var result = await sender.Send(new PruneOldTelemetryCommand(_retentionHours), stoppingToken);
                if (result.RemovedSamples > 0)
                {
                    _logger.LogInformation(
                        "Purged {Count} telemetry samples older than {Cutoff:O}",
                        result.RemovedSamples,
                        result.CutoffUtc);
                }
                if (result.RemovedAlerts > 0)
                {
                    _logger.LogInformation(
                        "Purged {Count} expired alert events older than {Cutoff:O}",
                        result.RemovedAlerts,
                        result.CutoffUtc);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Telemetry retention sweep failed");
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }
    }
}
