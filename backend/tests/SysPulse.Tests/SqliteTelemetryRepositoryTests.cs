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
    public async Task EnablesWal_SeedsDefaultRules_DownsamplesAndPurges()
    {
        var repo = new SqliteTelemetryRepository(_dbPath);
        await repo.InitializeAsync();

        var mode = await repo.GetJournalModeAsync();
        Assert.Equal("wal", mode.ToLowerInvariant());

        var rules = await repo.GetRulesAsync();
        Assert.Equal(4, rules.Count);

        var t0 = DateTimeOffset.UtcNow.AddMinutes(-10);
        for (var i = 0; i < 20; i++)
        {
            await repo.SaveSampleAsync(TestSamples.Create(t0.AddSeconds(i * 15), cpuTotal: 10 + i));
        }

        var latest = await repo.GetLatestSampleAsync();
        Assert.NotNull(latest);
        Assert.Equal(29, latest.Cpu.TotalPercent);

        var history = await repo.GetHistoryAsync(t0.AddSeconds(-1), maxPoints: 5);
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
            Status = AlertState.Firing,
            ObservedValue = 91.2,
            Threshold = 85.0,
            TimestampUtc = DateTimeOffset.UtcNow,
            Message = "CPU high"
        });
        var active = await repo.GetAlertsAsync(activeOnly: true, limit: 10);
        Assert.Single(active);

        var purged = await repo.PurgeSamplesOlderThanAsync(t0.AddSeconds(10 * 15));
        Assert.Equal(10, purged);

        var health = await repo.GetHealthAsync();
        Assert.Equal("ok", health.Database);
        Assert.NotNull(health.LastSampleUtc);
    }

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
