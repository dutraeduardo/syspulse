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
/// Lifecycle state of an alert rule evaluation or alert event.
/// </summary>
public enum AlertState
{
    /// <summary>Metric is within normal bounds.</summary>
    Ok,

    /// <summary>Condition holds but has not yet elapsed <c>ForSeconds</c>.</summary>
    Pending,

    /// <summary>Alert is actively firing and awaiting attention.</summary>
    Active,

    /// <summary>Active alert has been acknowledged by an operator.</summary>
    Acknowledged,

    /// <summary>Previously active alert has returned to normal bounds or was resolved manually.</summary>
    Resolved
}

/// <summary>
/// Catalog of metric selector keys supported by alert rules.
/// </summary>
public static class AlertMetrics
{
    /// <summary>All metric selector keys supported by the alert engine.</summary>
    public static readonly IReadOnlySet<string> Supported = new HashSet<string>(StringComparer.Ordinal)
    {
        "cpu.total_percent",
        "memory.used_percent",
        "swap.used_percent",
        "load.one_min",
        "thermal.max_celsius",
        "disk.used_percent",
        "disk.write_mb_per_sec",
        "net.rx_mb_per_sec"
    };

    /// <summary>Canonical rule ID for aggregate CPU threshold.</summary>
    public const string DefaultCpuRuleId = "default-cpu-high";

    /// <summary>Canonical rule ID for memory utilization threshold.</summary>
    public const string DefaultMemoryRuleId = "default-mem-high";

    /// <summary>Canonical rule ID for thermal sensor threshold.</summary>
    public const string DefaultTempRuleId = "default-temp-high";

    /// <summary>Canonical rule ID for root disk utilization threshold.</summary>
    public const string DefaultDiskRuleId = "default-disk-high";
}

/// <summary>
/// Simplified high-level alert thresholds exposed for desktop operator configuration.
/// </summary>
public sealed record AlertThresholds
{
    /// <summary>CPU utilization alert threshold percentage (0..100).</summary>
    public required double CpuPercent { get; init; }

    /// <summary>RAM utilization alert threshold percentage (0..100).</summary>
    public required double MemoryPercent { get; init; }

    /// <summary>Maximum thermal sensor threshold in degrees Celsius.</summary>
    public required double TempCelsius { get; init; }

    /// <summary>Root disk utilization alert threshold percentage (0..100).</summary>
    public required double DiskPercent { get; init; }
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

    /// <summary>Alert severity emitted when active.</summary>
    public required AlertSeverity Severity { get; init; }

    /// <summary>Sustained duration in seconds required before becoming active.</summary>
    public required int ForSeconds { get; init; }

    /// <summary>Minimum quiet period in seconds after resolution before re-activating.</summary>
    public required int CooldownSeconds { get; init; }

    /// <summary>Whether the rule is actively evaluated.</summary>
    public required bool Enabled { get; init; }
}

/// <summary>
/// Persisted alert event managed through <c>Active -&gt; Acknowledged -&gt; Resolved</c> lifecycle states.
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

    /// <summary>Lifecycle status (<see cref="AlertState.Active"/>, <see cref="AlertState.Acknowledged"/>, or <see cref="AlertState.Resolved"/>).</summary>
    public required AlertState Status { get; init; }

    /// <summary>Metric value observed at transition time.</summary>
    public required double ObservedValue { get; init; }

    /// <summary>Configured threshold value.</summary>
    public required double Threshold { get; init; }

    /// <summary>UTC timestamp of the transition.</summary>
    public required DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Human-readable summary message.</summary>
    public required string Message { get; init; }

    /// <summary>UTC timestamp when the alert was acknowledged, if any.</summary>
    public DateTimeOffset? AcknowledgedAtUtc { get; init; }

    /// <summary>UTC timestamp when the alert was resolved, if any.</summary>
    public DateTimeOffset? ResolvedAtUtc { get; init; }

    /// <summary>Optional operator identifier who acknowledged the alert.</summary>
    public string? AcknowledgedBy { get; init; }
}
