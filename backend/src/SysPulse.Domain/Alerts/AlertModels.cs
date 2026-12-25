namespace SysPulse.Domain.Alerts;

/// <summary>
/// Supported comparison operators for alert thresholds.
/// </summary>
public enum AlertOperator
{
    /// <summary>Triggers when the observed metric exceeds the threshold.</summary>
    Gt,

    /// <summary>Triggers when the observed metric falls below the threshold.</summary>
    Lt
}

/// <summary>
/// Alert severity classification.
/// </summary>
public enum AlertSeverity
{
    /// <summary>Informational event.</summary>
    Info,

    /// <summary>Warning condition requiring attention.</summary>
    Warning,

    /// <summary>Critical condition requiring immediate action.</summary>
    Critical
}

/// <summary>
/// Lifecycle state of an alert rule evaluation for a specific host.
/// </summary>
public enum AlertState
{
    /// <summary>Metric is within normal bounds.</summary>
    Ok,

    /// <summary>Condition holds but has not yet elapsed <c>ForSeconds</c>.</summary>
    Pending,

    /// <summary>Alert is actively firing.</summary>
    Firing,

    /// <summary>Previously firing alert has returned to normal bounds.</summary>
    Resolved
}

/// <summary>
/// Configurable rule evaluated against incoming telemetry samples.
/// </summary>
public sealed record AlertRule
{
    /// <summary>Unique rule identifier.</summary>
    public required string Id { get; init; }

    /// <summary>Human-readable rule title.</summary>
    public required string Name { get; init; }

    /// <summary>Metric selector name (for example <c>cpu.total_percent</c>).</summary>
    public required string Metric { get; init; }

    /// <summary>Threshold comparison operator.</summary>
    public required AlertOperator Operator { get; init; }

    /// <summary>Numeric threshold value.</summary>
    public required double Threshold { get; init; }

    /// <summary>Alert severity emitted when firing.</summary>
    public required AlertSeverity Severity { get; init; }

    /// <summary>Sustained duration in seconds required before firing.</summary>
    public required int ForSeconds { get; init; }

    /// <summary>Minimum quiet period in seconds after resolution before re-firing.</summary>
    public required int CooldownSeconds { get; init; }

    /// <summary>Whether the rule is actively evaluated.</summary>
    public required bool Enabled { get; init; }
}

/// <summary>
/// Persisted alert transition event emitted by <see cref="AlertEngine"/>.
/// </summary>
public sealed record AlertEvent
{
    /// <summary>Unique event identifier.</summary>
    public required string Id { get; init; }

    /// <summary>Originating alert rule identifier.</summary>
    public required string RuleId { get; init; }

    /// <summary>Snapshot of the rule name at transition time.</summary>
    public required string RuleName { get; init; }

    /// <summary>Host identifier for which the alert transitioned.</summary>
    public required string HostId { get; init; }

    /// <summary>Metric selector evaluated.</summary>
    public required string Metric { get; init; }

    /// <summary>Severity level.</summary>
    public required AlertSeverity Severity { get; init; }

    /// <summary>Transition status (<see cref="AlertState.Firing"/> or <see cref="AlertState.Resolved"/>).</summary>
    public required AlertState Status { get; init; }

    /// <summary>Metric value observed at transition time.</summary>
    public required double ObservedValue { get; init; }

    /// <summary>Configured threshold value.</summary>
    public required double Threshold { get; init; }

    /// <summary>UTC timestamp of the transition.</summary>
    public required DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Human-readable summary message.</summary>
    public required string Message { get; init; }
}
