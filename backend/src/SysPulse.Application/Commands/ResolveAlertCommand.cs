using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using MediatR;
using SysPulse.Application.Abstractions;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Commands;

/// <summary>
/// Command resolving an active or acknowledged alert event.
/// </summary>
public sealed record ResolveAlertCommand(string AlertId) : IRequest<CommandResult<AlertEvent>>;

/// <summary>Validates <see cref="ResolveAlertCommand"/>.</summary>
public sealed class ResolveAlertCommandValidator : AbstractValidator<ResolveAlertCommand>
{
    /// <summary>Configures validation rules.</summary>
    public ResolveAlertCommandValidator()
    {
        RuleFor(x => x.AlertId).NotEmpty().MaximumLength(64);
    }
}

/// <summary>
/// Handles <see cref="ResolveAlertCommand"/> by transitioning <c>Active|Acknowledged -&gt; Resolved</c>.
/// </summary>
public sealed class ResolveAlertCommandHandler
    : IRequestHandler<ResolveAlertCommand, CommandResult<AlertEvent>>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ITelemetryRepository _repository;
    private readonly IAlertEngine _alertEngine;
    private readonly ITelemetryBroadcaster _broadcaster;

    /// <summary>Creates a new resolve alert command handler.</summary>
    public ResolveAlertCommandHandler(
        ITelemetryRepository repository,
        IAlertEngine alertEngine,
        ITelemetryBroadcaster broadcaster)
    {
        _repository = repository;
        _alertEngine = alertEngine;
        _broadcaster = broadcaster;
    }

    /// <inheritdoc />
    public async Task<CommandResult<AlertEvent>> Handle(
        ResolveAlertCommand request,
        CancellationToken cancellationToken)
    {
        var existing = await _repository.GetAlertByIdAsync(request.AlertId, cancellationToken);
        if (existing is null)
        {
            return CommandResult<AlertEvent>.NotFound("alert not found");
        }
        if (existing.Status == AlertState.Resolved)
        {
            return CommandResult<AlertEvent>.Success(existing);
        }

        var updated = await _repository.UpdateAlertStatusAsync(
            request.AlertId,
            AlertState.Resolved,
            DateTimeOffset.UtcNow,
            existing.AcknowledgedBy,
            cancellationToken);

        if (updated is null)
        {
            return CommandResult<AlertEvent>.NotFound("alert not found");
        }

        _alertEngine.ForgetRule(updated.RuleId);
        _broadcaster.Publish(new SseMessage(
            "alert",
            updated.HostId,
            JsonSerializer.Serialize(updated, JsonOptions)));

        return CommandResult<AlertEvent>.Success(updated);
    }
}
