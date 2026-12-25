using System.Collections.Concurrent;
using SysPulse.Domain.Models;

namespace SysPulse.Domain.Alerts;

/// <summary>
/// Stateful alert evaluator enforcing <c>Ok -&gt; Pending -&gt; Firing -&gt; Resolved</c>
/// transitions with sustained duration (<c>ForSeconds</c>) and cooldown suppression.
/// </summary>
public sealed class AlertEngine
{
    /// <summary>All metric selector keys supported by the alert engine.</summary>
    public static readonly IReadOnlySet<string> SupportedMetrics = new HashSet<string>(StringComparer.Ordinal)
    {
        "cpu.total_percent",
        "memory.used_percent",
        "swap.used_percent",
        "load.one_min",
        "thermal.max_celsius",
        "disk.write_mb_per_sec",
        "net.rx_mb_per_sec"
    };

    private sealed class TrackedCondition
    {
        public AlertState State { get; set; } = AlertState.Ok;
        public DateTimeOffset? PendingSinceUtc { get; set; }
        public DateTimeOffset? LastResolvedUtc { get; set; }
    }

    private readonly ConcurrentDictionary<(string HostId, string RuleId), TrackedCondition> _states = new();

    /// <summary>
    /// Evaluates enabled rules against a telemetry sample and returns emitted transitions.
    /// </summary>
    /// <param name="sample">Incoming host telemetry sample.</param>
    /// <param name="rules">Current list of alert rules.</param>
    /// <returns>Zero or more newly fired or resolved alert events.</returns>
    public IReadOnlyList<AlertEvent> Evaluate(TelemetrySample sample, IReadOnlyList<AlertRule> rules)
    {
        var emitted = new List<AlertEvent>();
        var now = sample.TimestampUtc;

        foreach (var rule in rules)
        {
            var key = (sample.Host.HostId, rule.Id);
            if (!rule.Enabled)
            {
                _states.TryRemove(key, out _);
                continue;
            }

            if (!TryExtractMetric(sample, rule.Metric, out var observed))
            {
                continue;
            }

            var breached = rule.Operator == AlertOperator.Gt
                ? observed > rule.Threshold
                : observed < rule.Threshold;

            var tracker = _states.GetOrAdd(key, _ => new TrackedCondition());
            lock (tracker)
            {
                if (breached)
                {
                    if (tracker.State == AlertState.Firing)
                    {
                        continue;
                    }

                    if (tracker.LastResolvedUtc is DateTimeOffset resolvedAt
                        && rule.CooldownSeconds > 0
                        && (now - resolvedAt).TotalSeconds < rule.CooldownSeconds)
                    {
                        tracker.State = AlertState.Ok;
                        tracker.PendingSinceUtc = null;
                        continue;
                    }

                    if (tracker.State == AlertState.Ok || tracker.State == AlertState.Resolved)
                    {
                        tracker.State = AlertState.Pending;
                        tracker.PendingSinceUtc = now;
                    }

                    var heldSeconds = tracker.PendingSinceUtc.HasValue
                        ? (now - tracker.PendingSinceUtc.Value).TotalSeconds
                        : 0;

                    if (heldSeconds >= Math.Max(0, rule.ForSeconds))
                    {
                        tracker.State = AlertState.Firing;
                        emitted.Add(new AlertEvent
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            RuleId = rule.Id,
                            RuleName = rule.Name,
                            HostId = sample.Host.HostId,
                            Metric = rule.Metric,
                            Severity = rule.Severity,
                            Status = AlertState.Firing,
                            ObservedValue = Math.Round(observed, 2),
                            Threshold = rule.Threshold,
                            TimestampUtc = now,
                            Message = $"{rule.Name}: {rule.Metric} is {observed:F2} (threshold {(rule.Operator == AlertOperator.Gt ? ">" : "<")} {rule.Threshold:F2})"
                        });
                    }
                }
                else
                {
                    if (tracker.State == AlertState.Firing)
                    {
                        tracker.State = AlertState.Resolved;
                        tracker.PendingSinceUtc = null;
                        tracker.LastResolvedUtc = now;
                        emitted.Add(new AlertEvent
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            RuleId = rule.Id,
                            RuleName = rule.Name,
                            HostId = sample.Host.HostId,
                            Metric = rule.Metric,
                            Severity = rule.Severity,
                            Status = AlertState.Resolved,
                            ObservedValue = Math.Round(observed, 2),
                            Threshold = rule.Threshold,
                            TimestampUtc = now,
                            Message = $"Resolved: {rule.Name} returned to {observed:F2}"
                        });
                    }
                    else if (tracker.State == AlertState.Pending)
                    {
                        tracker.State = AlertState.Ok;
                        tracker.PendingSinceUtc = null;
                    }
                }
            }
        }

        return emitted;
    }

    /// <summary>
    /// Returns the current tracked lifecycle state for a host and rule pair.
    /// </summary>
    public AlertState GetState(string hostId, string ruleId)
    {
        if (!_states.TryGetValue((hostId, ruleId), out var tracker))
        {
            return AlertState.Ok;
        }
        lock (tracker)
        {
            return tracker.State;
        }
    }

    /// <summary>
    /// Removes tracked condition state for a deleted rule across all hosts.
    /// </summary>
    public void ForgetRule(string ruleId)
    {
        foreach (var key in _states.Keys)
        {
            if (key.RuleId == ruleId)
            {
                _states.TryRemove(key, out _);
            }
        }
    }

    /// <summary>
    /// Extracts the numeric value associated with a supported metric selector.
    /// </summary>
    public static bool TryExtractMetric(TelemetrySample sample, string metric, out double value)
    {
        switch (metric)
        {
            case "cpu.total_percent":
                value = sample.Cpu.TotalPercent;
                return true;
            case "memory.used_percent":
                value = sample.Memory.UsedPercent;
                return true;
            case "swap.used_percent":
                value = sample.Memory.SwapUsedPercent;
                return true;
            case "load.one_min":
                value = sample.Load.OneMin;
                return true;
            case "thermal.max_celsius":
                if (sample.Thermals.Count == 0)
                {
                    value = 0;
                    return false;
                }
                value = sample.Thermals.Max(t => t.TempCelsius);
                return true;
            case "disk.write_mb_per_sec":
                value = sample.Disks.Sum(d => d.WriteBytesPerSec) / (1024.0 * 1024.0);
                return true;
            case "net.rx_mb_per_sec":
                value = sample.Networks.Sum(n => n.RxBytesPerSec) / (1024.0 * 1024.0);
                return true;
            default:
                value = 0;
                return false;
        }
    }
}
