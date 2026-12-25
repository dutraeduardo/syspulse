using FluentValidation;
using MediatR;
using SysPulse.Application.Abstractions;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Commands;

/// <summary>
/// Command updating the core alert thresholds (CPU %, RAM %, Temp °C, Disk %).
/// </summary>
public sealed record UpdateAlertThresholdsCommand(AlertThresholds Thresholds) : IRequest<AlertThresholds>;

/// <summary>Validates <see cref="UpdateAlertThresholdsCommand"/>.</summary>
public sealed class UpdateAlertThresholdsCommandValidator : AbstractValidator<UpdateAlertThresholdsCommand>
{
    /// <summary>Configures threshold range rules.</summary>
    public UpdateAlertThresholdsCommandValidator()
    {
        RuleFor(x => x.Thresholds).NotNull();
        When(x => x.Thresholds is not null, () =>
        {
            RuleFor(x => x.Thresholds.CpuPercent)
                .Must(v => double.IsFinite(v) && v >= 1 && v <= 100)
                .WithMessage("cpu_percent must be between 1 and 100");
            RuleFor(x => x.Thresholds.MemoryPercent)
                .Must(v => double.IsFinite(v) && v >= 1 && v <= 100)
                .WithMessage("memory_percent must be between 1 and 100");
            RuleFor(x => x.Thresholds.TempCelsius)
                .Must(v => double.IsFinite(v) && v >= 20 && v <= 130)
                .WithMessage("temp_celsius must be between 20 and 130");
            RuleFor(x => x.Thresholds.DiskPercent)
                .Must(v => double.IsFinite(v) && v >= 1 && v <= 100)
                .WithMessage("disk_percent must be between 1 and 100");
        });
    }
}

/// <summary>
/// Handles <see cref="UpdateAlertThresholdsCommand"/> by updating the backing default rules and resetting engine state.
/// </summary>
public sealed class UpdateAlertThresholdsCommandHandler
    : IRequestHandler<UpdateAlertThresholdsCommand, AlertThresholds>
{
    private readonly ITelemetryRepository _repository;
    private readonly IAlertEngine _alertEngine;

    /// <summary>Creates a new update thresholds command handler.</summary>
    public UpdateAlertThresholdsCommandHandler(ITelemetryRepository repository, IAlertEngine alertEngine)
    {
        _repository = repository;
        _alertEngine = alertEngine;
    }

    /// <inheritdoc />
    public async Task<AlertThresholds> Handle(
        UpdateAlertThresholdsCommand request,
        CancellationToken cancellationToken)
    {
        var normalized = new AlertThresholds
        {
            CpuPercent = Math.Round(request.Thresholds.CpuPercent, 1),
            MemoryPercent = Math.Round(request.Thresholds.MemoryPercent, 1),
            TempCelsius = Math.Round(request.Thresholds.TempCelsius, 1),
            DiskPercent = Math.Round(request.Thresholds.DiskPercent, 1)
        };

        await _repository.SaveThresholdsAsync(normalized, cancellationToken);
        _alertEngine.ForgetRule(AlertMetrics.DefaultCpuRuleId);
        _alertEngine.ForgetRule(AlertMetrics.DefaultMemoryRuleId);
        _alertEngine.ForgetRule(AlertMetrics.DefaultTempRuleId);
        _alertEngine.ForgetRule(AlertMetrics.DefaultDiskRuleId);
        return normalized;
    }
}
