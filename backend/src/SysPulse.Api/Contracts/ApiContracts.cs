using SysPulse.Domain.Alerts;

namespace SysPulse.Api.Contracts;

/// <summary>
/// Response payload returned by <c>GET /health</c>.
/// </summary>
public sealed record HealthResponse
{
    /// <summary>Overall API health state.</summary>
    public required string Status { get; init; }

    /// <summary>SQLite database status.</summary>
    public required string Database { get; init; }

    /// <summary>Number of hosts seen in the last 5 minutes.</summary>
    public required int ActiveHosts { get; init; }

    /// <summary>UTC timestamp of the most recent telemetry sample, if any.</summary>
    public DateTimeOffset? LastSampleUtc { get; init; }

    /// <summary>Agent liveness derived from sample recency (<c>live</c>, <c>stale</c>, or <c>waiting</c>).</summary>
    public required string AgentStatus { get; init; }

    /// <summary>Wire contract version.</summary>
    public required int SchemaVersion { get; init; }
}

/// <summary>
/// Response payload returned by <c>POST /api/v1/ingest</c>.
/// </summary>
public sealed record IngestResponse
{
    /// <summary>Whether the sample was accepted and persisted.</summary>
    public required bool Accepted { get; init; }

    /// <summary>Number of alert state transitions emitted for this sample.</summary>
    public required int AlertsEmitted { get; init; }
}

/// <summary>
/// Request payload for creating or updating an alert rule.
/// </summary>
public sealed record UpsertRuleRequest
{
    /// <summary>Display name of the rule.</summary>
    public required string Name { get; init; }

    /// <summary>Supported metric selector key.</summary>
    public required string Metric { get; init; }

    /// <summary>Threshold operator (<c>Gt</c> or <c>Lt</c>).</summary>
    public required AlertOperator Operator { get; init; }

    /// <summary>Threshold numeric value.</summary>
    public required double Threshold { get; init; }

    /// <summary>Alert severity level.</summary>
    public required AlertSeverity Severity { get; init; }

    /// <summary>Sustained breach duration in seconds before firing.</summary>
    public required int ForSeconds { get; init; }

    /// <summary>Suppression window in seconds after resolution.</summary>
    public required int CooldownSeconds { get; init; }

    /// <summary>Whether the rule is active.</summary>
    public bool Enabled { get; init; } = true;
}
