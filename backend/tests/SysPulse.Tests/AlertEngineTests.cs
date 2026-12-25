using SysPulse.Domain.Alerts;
using SysPulse.Infrastructure.Alerts;
using Xunit;

namespace SysPulse.Tests;

public sealed class AlertEngineTests
{
    [Fact]
    public void StateMachine_TransitionsOkPendingActiveResolved_WithCooldown()
    {
        var engine = new AlertEngine();
        var rule = new AlertRule
        {
            Id = "r-cpu",
            Name = "CPU High",
            Metric = "cpu.total_percent",
            Operator = AlertOperator.Gt,
            Threshold = 80.0,
            Severity = AlertSeverity.Warning,
            ForSeconds = 10,
            CooldownSeconds = 30,
            Enabled = true
        };

        var t0 = DateTimeOffset.Parse("2026-12-25T15:00:00Z");

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0, cpuTotal: 30), [rule]));
        Assert.Equal(AlertState.Ok, engine.GetState("test-host", "r-cpu"));

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(1), cpuTotal: 90), [rule]));
        Assert.Equal(AlertState.Pending, engine.GetState("test-host", "r-cpu"));

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(6), cpuTotal: 92), [rule]));
        Assert.Equal(AlertState.Pending, engine.GetState("test-host", "r-cpu"));

        var active = engine.Evaluate(TestSamples.Create(t0.AddSeconds(11), cpuTotal: 95), [rule]);
        var activeEvent = Assert.Single(active);
        Assert.Equal(AlertState.Active, activeEvent.Status);
        Assert.Equal(95, activeEvent.ObservedValue);
        Assert.Equal(AlertState.Active, engine.GetState("test-host", "r-cpu"));

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(15), cpuTotal: 96), [rule]));

        var resolved = engine.Evaluate(TestSamples.Create(t0.AddSeconds(20), cpuTotal: 40), [rule]);
        var resolveEvent = Assert.Single(resolved);
        Assert.Equal(AlertState.Resolved, resolveEvent.Status);
        Assert.Equal(AlertState.Resolved, engine.GetState("test-host", "r-cpu"));

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(30), cpuTotal: 99), [rule]));
        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(45), cpuTotal: 99), [rule]));
        Assert.Equal(AlertState.Ok, engine.GetState("test-host", "r-cpu"));

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(51), cpuTotal: 91), [rule]));
        Assert.Equal(AlertState.Pending, engine.GetState("test-host", "r-cpu"));
        var reactivated = engine.Evaluate(TestSamples.Create(t0.AddSeconds(62), cpuTotal: 91), [rule]);
        Assert.Single(reactivated);
        Assert.Equal(AlertState.Active, reactivated[0].Status);
    }

    [Fact]
    public void TransientSpike_ResetsPendingToOkWithoutActivating()
    {
        var engine = new AlertEngine();
        var rule = new AlertRule
        {
            Id = "r-temp",
            Name = "Temp Spike",
            Metric = "thermal.max_celsius",
            Operator = AlertOperator.Gt,
            Threshold = 85.0,
            Severity = AlertSeverity.Critical,
            ForSeconds = 10,
            CooldownSeconds = 0,
            Enabled = true
        };

        var t0 = DateTimeOffset.Parse("2026-12-25T15:00:00Z");
        Assert.Empty(engine.Evaluate(TestSamples.Create(t0, tempCelsius: 90), [rule]));
        Assert.Equal(AlertState.Pending, engine.GetState("test-host", "r-temp"));

        Assert.Empty(engine.Evaluate(TestSamples.Create(t0.AddSeconds(5), tempCelsius: 60), [rule]));
        Assert.Equal(AlertState.Ok, engine.GetState("test-host", "r-temp"));
    }

    [Fact]
    public void MultipleRules_EvaluateIndependently_IncludingDiskUsedPercent()
    {
        var engine = new AlertEngine();
        var rules = new[]
        {
            new AlertRule
            {
                Id = "r-disk-used",
                Name = "Disk Full",
                Metric = "disk.used_percent",
                Operator = AlertOperator.Gt,
                Threshold = 80.0,
                Severity = AlertSeverity.Warning,
                ForSeconds = 0,
                CooldownSeconds = 0,
                Enabled = true
            },
            new AlertRule
            {
                Id = "r-net-low",
                Name = "Low Network RX",
                Metric = "net.rx_mb_per_sec",
                Operator = AlertOperator.Lt,
                Threshold = 1.0,
                Severity = AlertSeverity.Info,
                ForSeconds = 0,
                CooldownSeconds = 0,
                Enabled = true
            }
        };

        var t0 = DateTimeOffset.Parse("2026-12-25T15:00:00Z");
        var sample = TestSamples.Create(t0, netRxBps: 100 * 1024, diskUsedPercent: 91.5);
        var events = engine.Evaluate(sample, rules);
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.RuleId == "r-disk-used" && e.Status == AlertState.Active);
        Assert.Contains(events, e => e.RuleId == "r-net-low" && e.Status == AlertState.Active);
    }
}
