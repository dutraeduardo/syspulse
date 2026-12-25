using SysPulse.Domain.Alerts;
using SysPulse.Domain.Models;

namespace SysPulse.Domain.Interfaces;

/// <summary>
/// Summary metadata exposed by the API health check endpoint.
/// </summary>
public sealed record RepositoryHealth
{
    /// <summary>Database connectivity status (<c>ok</c> or error text).</summary>
    public required string Database { get; init; }

    /// <summary>Number of distinct hosts reporting within the last 5 minutes.</summary>
    public required int ActiveHosts { get; init; }

    /// <summary>UTC timestamp of the most recent ingested sample, if any.</summary>
    public DateTimeOffset? LastSampleUtc { get; init; }
}

/// <summary>
/// Storage contract for telemetry samples, alert rules, and alert events.
/// </summary>
public interface ITelemetryRepository
{
    /// <summary>Initializes schema, WAL mode, indexes, and default alert rules.</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists a single telemetry sample.</summary>
    Task SaveSampleAsync(TelemetrySample sample, CancellationToken cancellationToken = default);

    /// <summary>Retrieves the latest telemetry sample, optionally filtered by host.</summary>
    Task<TelemetrySample?> GetLatestSampleAsync(string? hostId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves chronologically ordered samples since <paramref name="sinceUtc"/>,
    /// deterministically downsampled when exceeding <paramref name="maxPoints"/>.
    /// </summary>
    Task<IReadOnlyList<TelemetrySample>> GetHistoryAsync(
        DateTimeOffset sinceUtc,
        int maxPoints,
        string? hostId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Persists a fired or resolved alert event.</summary>
    Task SaveAlertEventAsync(AlertEvent alertEvent, CancellationToken cancellationToken = default);

    /// <summary>Lists active or historical alert events.</summary>
    Task<IReadOnlyList<AlertEvent>> GetAlertsAsync(
        bool activeOnly,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Lists all configured alert rules.</summary>
    Task<IReadOnlyList<AlertRule>> GetRulesAsync(CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single alert rule by identifier.</summary>
    Task<AlertRule?> GetRuleByIdAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Creates or inserts a new alert rule.</summary>
    Task UpsertRuleAsync(AlertRule rule, CancellationToken cancellationToken = default);

    /// <summary>Deletes an alert rule by identifier. Returns <c>true</c> if deleted.</summary>
    Task<bool> DeleteRuleAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Deletes telemetry samples strictly older than <paramref name="cutoffUtc"/>.</summary>
    Task<int> PurgeSamplesOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes alert events strictly older than <paramref name="cutoffUtc"/> while preserving
    /// the latest <c>Firing</c> event of any still-active <c>(rule_id, host_id)</c> pair so
    /// active alerts are never dropped and resolved alerts cannot resurrect stale firings.
    /// </summary>
    Task<int> PurgeResolvedAlertsOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default);

    /// <summary>Queries repository connectivity, active host count, and last sample time.</summary>
    Task<RepositoryHealth> GetHealthAsync(CancellationToken cancellationToken = default);
}
