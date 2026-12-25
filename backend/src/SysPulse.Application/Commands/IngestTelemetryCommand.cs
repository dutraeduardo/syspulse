using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using MediatR;
using SysPulse.Application.Abstractions;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;

namespace SysPulse.Application.Commands;

/// <summary>
/// Result returned after ingesting a telemetry sample.
/// </summary>
/// <param name="Accepted">Whether the sample was persisted.</param>
/// <param name="AlertsEmitted">Number of alert state transitions emitted.</param>
/// <param name="HostId">Host identifier of the ingested sample.</param>
public sealed record IngestTelemetryResult(bool Accepted, int AlertsEmitted, string HostId);

/// <summary>
/// Command persisting a telemetry sample, publishing SSE updates, and evaluating alert rules.
/// </summary>
public sealed record IngestTelemetryCommand(TelemetrySample Sample) : IRequest<IngestTelemetryResult>;

/// <summary>
/// FluentValidation validator enforcing strict bounds on incoming telemetry samples.
/// </summary>
public sealed class IngestTelemetryCommandValidator : AbstractValidator<IngestTelemetryCommand>
{
    /// <summary>Configures telemetry validation rules.</summary>
    public IngestTelemetryCommandValidator()
    {
        RuleFor(x => x.Sample).NotNull().WithMessage("telemetry sample must not be null");

        When(x => x.Sample is not null, () =>
        {
            RuleFor(x => x.Sample.SchemaVersion)
                .Equal(1)
                .WithMessage("unsupported schema_version (expected 1)");

            RuleFor(x => x.Sample.Host).NotNull().WithMessage("telemetry sections must not be null");
            RuleFor(x => x.Sample.Cpu).NotNull().WithMessage("telemetry sections must not be null");
            RuleFor(x => x.Sample.Memory).NotNull().WithMessage("telemetry sections must not be null");
            RuleFor(x => x.Sample.Load).NotNull().WithMessage("telemetry sections must not be null");
            RuleFor(x => x.Sample.Disks).NotNull().WithMessage("telemetry sections must not be null");
            RuleFor(x => x.Sample.Networks).NotNull().WithMessage("telemetry sections must not be null");
            RuleFor(x => x.Sample.Thermals).NotNull().WithMessage("telemetry sections must not be null");

            RuleFor(x => x.Sample.TimestampUtc)
                .Must(ts => ts <= DateTimeOffset.UtcNow.AddMinutes(5))
                .WithMessage("timestamp_utc cannot be more than 5 minutes in the future");

            When(x => x.Sample.Host is not null, () =>
            {
                RuleFor(x => x.Sample.Host.HostId)
                    .NotEmpty()
                    .MaximumLength(128)
                    .WithMessage("invalid host.host_id");
                RuleFor(x => x.Sample.Host.Hostname)
                    .NotNull()
                    .MaximumLength(255)
                    .WithMessage("host metadata exceeds maximum length");
                RuleFor(x => x.Sample.Host.KernelRelease)
                    .NotNull()
                    .MaximumLength(128)
                    .WithMessage("host metadata exceeds maximum length");
            });

            When(x => x.Sample.Cpu is not null, () =>
            {
                RuleFor(x => x.Sample.Cpu.TotalPercent)
                    .Must(v => double.IsFinite(v) && v >= 0 && v <= 100.01)
                    .WithMessage("invalid cpu.total_percent");
                RuleFor(x => x.Sample.Cpu.Cores)
                    .NotNull()
                    .Must(c => c is not null && c.Count <= 512)
                    .WithMessage("telemetry collection exceeds maximum allowed cardinality");
                RuleFor(x => x.Sample.Cpu.Cores)
                    .Must(cores => cores is null || cores.All(c =>
                        c is not null && double.IsFinite(c.TotalPercent) && c.TotalPercent >= 0 && c.TotalPercent <= 100.01))
                    .WithMessage("invalid cpu core metric");
            });

            When(x => x.Sample.Memory is not null, () =>
            {
                RuleFor(x => x.Sample.Memory.UsedPercent)
                    .Must(v => double.IsFinite(v) && v >= 0 && v <= 100.01)
                    .WithMessage("invalid memory.used_percent");
            });

            When(x => x.Sample.Load is not null, () =>
            {
                RuleFor(x => x.Sample.Load.OneMin)
                    .Must(v => double.IsFinite(v) && v >= 0)
                    .WithMessage("invalid load.one_min");
            });

            When(x => x.Sample.Disks is not null, () =>
            {
                RuleFor(x => x.Sample.Disks.Count)
                    .LessThanOrEqualTo(128)
                    .WithMessage("telemetry collection exceeds maximum allowed cardinality");
                RuleFor(x => x.Sample.Disks)
                    .Must(disks => disks.All(d =>
                        d is not null
                        && double.IsFinite(d.ReadBytesPerSec) && d.ReadBytesPerSec >= 0
                        && double.IsFinite(d.WriteBytesPerSec) && d.WriteBytesPerSec >= 0))
                    .WithMessage("invalid disk throughput metric");
            });

            When(x => x.Sample.Networks is not null, () =>
            {
                RuleFor(x => x.Sample.Networks.Count)
                    .LessThanOrEqualTo(128)
                    .WithMessage("telemetry collection exceeds maximum allowed cardinality");
                RuleFor(x => x.Sample.Networks)
                    .Must(nets => nets.All(n =>
                        n is not null
                        && double.IsFinite(n.RxBytesPerSec) && n.RxBytesPerSec >= 0
                        && double.IsFinite(n.TxBytesPerSec) && n.TxBytesPerSec >= 0))
                    .WithMessage("invalid network throughput metric");
            });

            When(x => x.Sample.Thermals is not null, () =>
            {
                RuleFor(x => x.Sample.Thermals.Count)
                    .LessThanOrEqualTo(256)
                    .WithMessage("telemetry collection exceeds maximum allowed cardinality");
                RuleFor(x => x.Sample.Thermals)
                    .Must(thermals => thermals.All(t => t is not null && double.IsFinite(t.TempCelsius)))
                    .WithMessage("invalid thermal sensor metric");
            });

            When(x => x.Sample.DiskUsedPercent.HasValue, () =>
            {
                RuleFor(x => x.Sample.DiskUsedPercent!.Value)
                    .Must(v => double.IsFinite(v) && v >= 0 && v <= 100.01)
                    .WithMessage("invalid disk_used_percent");
            });
        });
    }
}

/// <summary>
/// Handles <see cref="IngestTelemetryCommand"/> by storing the sample, fanning out SSE messages, and evaluating alerts.
/// </summary>
public sealed class IngestTelemetryCommandHandler : IRequestHandler<IngestTelemetryCommand, IngestTelemetryResult>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ITelemetryRepository _repository;
    private readonly IAlertEngine _alertEngine;
    private readonly ITelemetryBroadcaster _broadcaster;

    /// <summary>Creates a new ingest command handler.</summary>
    public IngestTelemetryCommandHandler(
        ITelemetryRepository repository,
        IAlertEngine alertEngine,
        ITelemetryBroadcaster broadcaster)
    {
        _repository = repository;
        _alertEngine = alertEngine;
        _broadcaster = broadcaster;
    }

    /// <inheritdoc />
    public async Task<IngestTelemetryResult> Handle(
        IngestTelemetryCommand request,
        CancellationToken cancellationToken)
    {
        var sample = request.Sample;
        await _repository.SaveSampleAsync(sample, cancellationToken);
        _broadcaster.Publish(new SseMessage(
            "telemetry",
            sample.Host.HostId,
            JsonSerializer.Serialize(sample, JsonOptions)));

        var rules = await _repository.GetRulesAsync(cancellationToken);
        var emittedAlerts = _alertEngine.Evaluate(sample, rules);
        foreach (var alert in emittedAlerts)
        {
            await _repository.SaveAlertEventAsync(alert, cancellationToken);
            _broadcaster.Publish(new SseMessage(
                "alert",
                alert.HostId,
                JsonSerializer.Serialize(alert, JsonOptions)));
        }

        return new IngestTelemetryResult(true, emittedAlerts.Count, sample.Host.HostId);
    }
}
