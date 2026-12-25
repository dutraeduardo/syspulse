using FluentValidation;
using MediatR;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Commands;

/// <summary>
/// Result returned after pruning expired telemetry samples and resolved alert events.
/// </summary>
public sealed record PruneOldTelemetryResult(int RemovedSamples, int RemovedAlerts, DateTimeOffset CutoffUtc);

/// <summary>
/// Command purging telemetry samples and expired non-open alert events strictly older than <paramref name="RetentionHours"/>.
/// </summary>
public sealed record PruneOldTelemetryCommand(int RetentionHours) : IRequest<PruneOldTelemetryResult>;

/// <summary>Validates <see cref="PruneOldTelemetryCommand"/>.</summary>
public sealed class PruneOldTelemetryCommandValidator : AbstractValidator<PruneOldTelemetryCommand>
{
    /// <summary>Configures retention window bounds.</summary>
    public PruneOldTelemetryCommandValidator()
    {
        RuleFor(x => x.RetentionHours).InclusiveBetween(1, 24 * 30);
    }
}

/// <summary>
/// Handles <see cref="PruneOldTelemetryCommand"/> with anti-ghost preservation for active/acknowledged alerts.
/// </summary>
public sealed class PruneOldTelemetryCommandHandler
    : IRequestHandler<PruneOldTelemetryCommand, PruneOldTelemetryResult>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new retention pruning command handler.</summary>
    public PruneOldTelemetryCommandHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public async Task<PruneOldTelemetryResult> Handle(
        PruneOldTelemetryCommand request,
        CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow - TimeSpan.FromHours(request.RetentionHours);
        var removedSamples = await _repository.PurgeSamplesOlderThanAsync(cutoff, cancellationToken);
        var removedAlerts = await _repository.PurgeResolvedAlertsOlderThanAsync(cutoff, cancellationToken);
        return new PruneOldTelemetryResult(removedSamples, removedAlerts, cutoff);
    }
}
