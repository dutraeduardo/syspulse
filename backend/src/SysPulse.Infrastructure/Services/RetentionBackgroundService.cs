using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Infrastructure.Services;

/// <summary>
/// Periodically removes telemetry samples and resolved alert events older than the configured retention horizon.
/// </summary>
public sealed class RetentionBackgroundService : BackgroundService
{
    private readonly ITelemetryRepository _repository;
    private readonly TimeSpan _retentionWindow;
    private readonly ILogger<RetentionBackgroundService> _logger;

    /// <summary>
    /// Creates a new retention pruning hosted service.
    /// </summary>
    public RetentionBackgroundService(
        ITelemetryRepository repository,
        int retentionHours,
        ILogger<RetentionBackgroundService> logger)
    {
        _repository = repository;
        _retentionWindow = TimeSpan.FromHours(Math.Clamp(retentionHours, 1, 24 * 30));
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
                var cutoff = DateTimeOffset.UtcNow - _retentionWindow;
                var removedSamples = await _repository.PurgeSamplesOlderThanAsync(cutoff, stoppingToken);
                if (removedSamples > 0)
                {
                    _logger.LogInformation("Purged {Count} telemetry samples older than {Cutoff:O}", removedSamples, cutoff);
                }

                var removedAlerts = await _repository.PurgeResolvedAlertsOlderThanAsync(cutoff, stoppingToken);
                if (removedAlerts > 0)
                {
                    _logger.LogInformation("Purged {Count} expired alert events older than {Cutoff:O}", removedAlerts, cutoff);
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
