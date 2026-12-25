using SysPulse.Domain.Alerts;
using SysPulse.Infrastructure.Persistence;
using Xunit;

namespace SysPulse.Tests;

public sealed class SqliteTelemetryRepositoryTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"syspulse_repo_test_{Guid.NewGuid():N}.db");

    [Fact]
    public async Task EnablesWal_SeedsDefaultRules_TracksHosts_DownsamplesAndPurges()
    {
        using var repo = new SqliteTelemetryRepository(_dbPath);
        await repo.InitializeAsync();

        var mode = await repo.GetJournalModeAsync();
        Assert.Equal("wal", mode.ToLowerInvariant());

        var rules = await repo.GetRulesAsync();
        Assert.Equal(5, rules.Count);

        var t0 = DateTimeOffset.UtcNow.AddMinutes(-10);
        for (var i = 0; i < 20; i++)
        {
            await repo.SaveSampleAsync(TestSamples.Create(t0.AddSeconds(i * 15), cpuTotal: 10 + i));
        }
        await repo.SaveSampleAsync(TestSamples.Create(DateTimeOffset.UtcNow, hostId: "edge-node", cpuTotal: 55));

        var hosts = await repo.GetHostsAsync();
        Assert.Equal(2, hosts.Count);
        Assert.Contains(hosts, h => h.HostId == "edge-node" && h.IsLive);

        var latest = await repo.GetLatestSampleAsync("test-host");
        Assert.NotNull(latest);
        Assert.Equal(29, latest.Cpu.TotalPercent);

        var history = await repo.GetHistoryAsync(t0.AddSeconds(-1), maxPoints: 5, hostId: "test-host");
        Assert.Equal(5, history.Count);
        Assert.Equal(10, history[0].Cpu.TotalPercent);
        Assert.Equal(29, history[^1].Cpu.TotalPercent);

        await repo.SaveAlertEventAsync(new AlertEvent
        {
            Id = "evt-1",
            RuleId = "default-cpu-high",
            RuleName = "High CPU Utilization",
            HostId = "test-host",
            Metric = "cpu.total_percent",
            Severity = AlertSeverity.Warning,
            Status = AlertState.Active,
            ObservedValue = 91.2,
            Threshold = 85.0,
            TimestampUtc = DateTimeOffset.UtcNow,
            Message = "CPU high"
        });
        var active = await repo.GetAlertsAsync("active", limit: 10);
        Assert.Single(active);

        var acked = await repo.UpdateAlertStatusAsync("evt-1", AlertState.Acknowledged, DateTimeOffset.UtcNow, "admin");
        Assert.NotNull(acked);
        Assert.Equal(AlertState.Acknowledged, acked.Status);
        Assert.Equal("admin", acked.AcknowledgedBy);

        var thresholds = new AlertThresholds
        {
            CpuPercent = 72.5,
            MemoryPercent = 80.0,
            TempCelsius = 78.0,
            DiskPercent = 88.0
        };
        await repo.SaveThresholdsAsync(thresholds);
        var loaded = await repo.GetThresholdsAsync();
        Assert.Equal(thresholds, loaded);

        var purged = await repo.PurgeSamplesOlderThanAsync(t0.AddSeconds(10 * 15));
        Assert.Equal(10, purged);

        var health = await repo.GetHealthAsync();
        Assert.Equal("ok", health.Database);
        Assert.NotNull(health.LastSampleUtc);
    }

    [Fact]
    public async Task PurgeResolvedAlerts_PreservesActiveAndAcknowledgedWithoutGhosts()
    {
        using var repo = new SqliteTelemetryRepository(_dbPath);
        await repo.InitializeAsync();

        var cutoff = DateTimeOffset.UtcNow.AddHours(-24);

        // Pair A: old Active + old Resolved -> both purged.
        await repo.SaveAlertEventAsync(MakeAlert("a-act", "rule-a", "host-1", AlertState.Active, cutoff.AddHours(-3)));
        await repo.SaveAlertEventAsync(MakeAlert("a-res", "rule-a", "host-1", AlertState.Resolved, cutoff.AddHours(-2)));

        // Pair B: old Active still open -> preserved.
        await repo.SaveAlertEventAsync(MakeAlert("b-act", "rule-b", "host-1", AlertState.Active, cutoff.AddHours(-5)));

        // Pair C: old Active + recent Resolved -> old Active purged, recent Resolved preserved.
        await repo.SaveAlertEventAsync(MakeAlert("c-act", "rule-c", "host-1", AlertState.Active, cutoff.AddHours(-4)));
        await repo.SaveAlertEventAsync(MakeAlert("c-res", "rule-c", "host-1", AlertState.Resolved, cutoff.AddMinutes(10)));

        // Pair D: old Acknowledged still open -> preserved.
        await repo.SaveAlertEventAsync(MakeAlert("d-ack", "rule-d", "host-1", AlertState.Acknowledged, cutoff.AddHours(-6)));

        var purged = await repo.PurgeResolvedAlertsOlderThanAsync(cutoff);
        Assert.Equal(3, purged);

        var active = await repo.GetAlertsAsync("active", limit: 10);
        Assert.Equal(2, active.Count);
        Assert.Contains(active, a => a.Id == "b-act");
        Assert.Contains(active, a => a.Id == "d-ack");

        var all = await repo.GetAlertsAsync("all", limit: 10);
        Assert.Equal(3, all.Count);
        Assert.Contains(all, e => e.Id == "b-act");
        Assert.Contains(all, e => e.Id == "c-res");
        Assert.Contains(all, e => e.Id == "d-ack");
    }

    private static AlertEvent MakeAlert(
        string id,
        string ruleId,
        string hostId,
        AlertState status,
        DateTimeOffset timestampUtc) => new()
    {
        Id = id,
        RuleId = ruleId,
        RuleName = ruleId,
        HostId = hostId,
        Metric = "cpu.total_percent",
        Severity = AlertSeverity.Warning,
        Status = status,
        ObservedValue = status == AlertState.Resolved ? 20.0 : 95.0,
        Threshold = 85.0,
        TimestampUtc = timestampUtc,
        Message = $"{ruleId} {status}"
    };

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* best-effort cleanup */ }
            }
        }
    }
}
