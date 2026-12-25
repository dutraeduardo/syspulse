using SysPulse.Domain.Alerts;
using SysPulse.Domain.Models;

namespace SysPulse.Application.Abstractions;

/// <summary>
/// Stateful alert evaluator enforcing rule lifecycle transitions with duration and cooldown suppression.
/// </summary>
public interface IAlertEngine
{
    /// <summary>
    /// Evaluates enabled rules against a telemetry sample and returns emitted transitions.
    /// </summary>
    IReadOnlyList<AlertEvent> Evaluate(TelemetrySample sample, IReadOnlyList<AlertRule> rules);

    /// <summary>
    /// Returns the current tracked lifecycle state for a host and rule pair.
    /// </summary>
    AlertState GetState(string hostId, string ruleId);

    /// <summary>
    /// Removes tracked condition state for a deleted or materially modified rule across all hosts.
    /// </summary>
    void ForgetRule(string ruleId);
}
