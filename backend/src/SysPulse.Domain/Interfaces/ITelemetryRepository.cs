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
/// Storage contract for telemetry samples, hosts, alert rules, thresholds, and alert events.
/// </summary>
public interface ITelemetryRepository
{
    /// <summary>Initializes schema, WAL mode, indexes, migrations, and default alert rules.</summary>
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

    /// <summary>Lists all distinct hosts observed in the telemetry store.</summary>
    Task<IReadOnlyList<HostSummary>> GetHostsAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists an active or resolved alert event.</summary>
    Task SaveAlertEventAsync(AlertEvent alertEvent, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single alert event by identifier.</summary>
    Task<AlertEvent?> GetAlertByIdAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an alert event's lifecycle state (<see cref="AlertState.Acknowledged"/> or <see cref="AlertState.Resolved"/>).
    /// Returns the updated event, or <c>null</c> if not found.
    /// </summary>
    Task<AlertEvent?> UpdateAlertStatusAsync(
        string id,
        AlertState status,
        DateTimeOffset timestampUtc,
        string? acknowledgedBy = null,
        CancellationToken cancellationToken = default);

    /// <summary>Lists alert events filtered by optional status (<c>active</c>, <c>acknowledged</c>, <c>resolved</c>, or <c>all</c>).</summary>
    Task<IReadOnlyList<AlertEvent>> GetAlertsAsync(
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Lists all configured alert rules.</summary>
    Task<IReadOnlyList<AlertRule>> GetRulesAsync(CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single alert rule by identifier.</summary>
    Task<AlertRule?> GetRuleByIdAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Creates or updates an alert rule.</summary>
    Task UpsertRuleAsync(AlertRule rule, CancellationToken cancellationToken = default);

    /// <summary>Deletes an alert rule by identifier. Returns <c>true</c> if deleted.</summary>
    Task<bool> DeleteRuleAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Reads the simplified core alert thresholds (CPU, RAM, Temp, Disk).</summary>
    Task<AlertThresholds> GetThresholdsAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists the simplified core alert thresholds into their backing alert rules.</summary>
    Task SaveThresholdsAsync(AlertThresholds thresholds, CancellationToken cancellationToken = default);

    /// <summary>Deletes telemetry samples strictly older than <paramref name="cutoffUtc"/>.</summary>
    Task<int> PurgeSamplesOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes alert events strictly older than <paramref name="cutoffUtc"/> while preserving
    /// the latest <c>Active</c> or <c>Acknowledged</c> event of any open <c>(rule_id, host_id)</c> pair so
    /// open alerts are never dropped and resolved alerts cannot resurrect stale ghosts.
    /// </summary>
    Task<int> PurgeResolvedAlertsOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default);

    /// <summary>Queries repository connectivity, active host count, and last sample time.</summary>
    Task<RepositoryHealth> GetHealthAsync(CancellationToken cancellationToken = default);
}
