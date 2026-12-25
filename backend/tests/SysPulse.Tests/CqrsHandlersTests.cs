using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SysPulse.Application;
using SysPulse.Application.Abstractions;
using SysPulse.Application.Commands;
using SysPulse.Application.Queries;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;
using SysPulse.Infrastructure.Alerts;
using SysPulse.Infrastructure.Persistence;
using SysPulse.Infrastructure.Streaming;
using Xunit;

namespace SysPulse.Tests;

public sealed class CqrsHandlersTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"syspulse_cqrs_test_{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly ISender _sender;

    public CqrsHandlersTests()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Debug));
        services.AddSysPulseApplication();
        services.AddSingleton<ITelemetryRepository>(_ => new SqliteTelemetryRepository(_dbPath));
        services.AddSingleton<AlertEngine>();
        services.AddSingleton<IAlertEngine>(sp => sp.GetRequiredService<AlertEngine>());
        services.AddSingleton<TelemetryBroadcaster>();
        services.AddSingleton<ITelemetryBroadcaster>(sp => sp.GetRequiredService<TelemetryBroadcaster>());
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<ITelemetryRepository>().InitializeAsync().GetAwaiter().GetResult();
        _sender = _provider.GetRequiredService<ISender>();
    }

    [Fact]
    public async Task Ingest_Query_Thresholds_Ack_Resolve_And_Prune_WorkThroughMediatR()
    {
        // Update thresholds to immediate-trigger friendly values via rule + thresholds commands.
        var thresholds = await _sender.Send(new UpdateAlertThresholdsCommand(new AlertThresholds
        {
            CpuPercent = 70,
            MemoryPercent = 75,
            TempCelsius = 80,
            DiskPercent = 85
        }));
        Assert.Equal(70, thresholds.CpuPercent);

        var fetchedThresholds = await _sender.Send(new GetAlertThresholdsQuery());
        Assert.Equal(85, fetchedThresholds.DiskPercent);

        // Create immediate rule to verify alert lifecycle through CQRS handlers.
        var rule = await _sender.Send(new CreateAlertRuleCommand(new RuleDefinition(
            "CQRS CPU Burst",
            "cpu.total_percent",
            AlertOperator.Gt,
            60,
            AlertSeverity.Critical,
            0,
            0,
            true)));

        // Ingest sample triggering alert.
        var oldSample = TestSamples.Create(DateTimeOffset.UtcNow.AddHours(-3), hostId: "node-alpha", cpuTotal: 88);
        var liveSample = TestSamples.Create(DateTimeOffset.UtcNow, hostId: "node-beta", cpuTotal: 88);
        var ingestOld = await _sender.Send(new IngestTelemetryCommand(oldSample));
        var ingestLive = await _sender.Send(new IngestTelemetryCommand(liveSample));
        Assert.True(ingestOld.Accepted);
        Assert.Equal(1, ingestLive.AlertsEmitted);

        var hosts = await _sender.Send(new GetHostsQuery());
        Assert.Equal(2, hosts.Count);

        var latest = await _sender.Send(new GetLatestMetricsQuery("node-beta"));
        Assert.NotNull(latest);
        Assert.Equal("node-beta", latest.Host.HostId);

        var history = await _sender.Send(new GetMetricsHistoryQuery("1m", 10, "node-beta"));
        Assert.Single(history);

        var alerts = await _sender.Send(new GetAlertsQuery("active", 20));
        var alert = Assert.Single(alerts, a => a.HostId == "node-beta" && a.RuleId == rule.Id);
        Assert.Equal(AlertState.Active, alert.Status);

        var ack = await _sender.Send(new AcknowledgeAlertCommand(alert.Id, "sre"));
        Assert.Equal(CommandStatus.Ok, ack.Status);
        Assert.Equal(AlertState.Acknowledged, ack.Value?.Status);

        var resolve = await _sender.Send(new ResolveAlertCommand(alert.Id));
        Assert.Equal(CommandStatus.Ok, resolve.Status);
        Assert.Equal(AlertState.Resolved, resolve.Value?.Status);

        // Cannot acknowledge a resolved alert -> Conflict
        var ackAfterResolve = await _sender.Send(new AcknowledgeAlertCommand(alert.Id, "sre"));
        Assert.Equal(CommandStatus.Conflict, ackAfterResolve.Status);

        // Prune removes only samples older than 1 hour
        var pruned = await _sender.Send(new PruneOldTelemetryCommand(1));
        Assert.Equal(1, pruned.RemovedSamples);
    }

    [Fact]
    public async Task ValidationBehavior_RejectsInvalidThresholdsAndTelemetry()
    {
        await Assert.ThrowsAsync<ValidationException>(() =>
            _sender.Send(new UpdateAlertThresholdsCommand(new AlertThresholds
            {
                CpuPercent = 150,
                MemoryPercent = 80,
                TempCelsius = 80,
                DiskPercent = 80
            })));

        await Assert.ThrowsAsync<ValidationException>(() =>
            _sender.Send(new IngestTelemetryCommand(
                TestSamples.Create(DateTimeOffset.UtcNow, cpuTotal: -5))));
    }

    public void Dispose()
    {
        _provider.Dispose();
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
