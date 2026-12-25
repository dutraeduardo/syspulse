using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using MediatR;
using SysPulse.Application.Abstractions;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Commands;

/// <summary>
/// Command acknowledging an active alert event.
/// </summary>
public sealed record AcknowledgeAlertCommand(string AlertId, string? AcknowledgedBy = null)
    : IRequest<CommandResult<AlertEvent>>;

/// <summary>Validates <see cref="AcknowledgeAlertCommand"/>.</summary>
public sealed class AcknowledgeAlertCommandValidator : AbstractValidator<AcknowledgeAlertCommand>
{
    /// <summary>Configures validation rules.</summary>
    public AcknowledgeAlertCommandValidator()
    {
        RuleFor(x => x.AlertId).NotEmpty().MaximumLength(64);
        RuleFor(x => x.AcknowledgedBy).MaximumLength(64).When(x => x.AcknowledgedBy is not null);
    }
}

/// <summary>
/// Handles <see cref="AcknowledgeAlertCommand"/> by transitioning <c>Active -&gt; Acknowledged</c>.
/// </summary>
public sealed class AcknowledgeAlertCommandHandler
    : IRequestHandler<AcknowledgeAlertCommand, CommandResult<AlertEvent>>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ITelemetryRepository _repository;
    private readonly ITelemetryBroadcaster _broadcaster;

    /// <summary>Creates a new acknowledge alert command handler.</summary>
    public AcknowledgeAlertCommandHandler(
        ITelemetryRepository repository,
        ITelemetryBroadcaster broadcaster)
    {
        _repository = repository;
        _broadcaster = broadcaster;
    }

    /// <inheritdoc />
    public async Task<CommandResult<AlertEvent>> Handle(
        AcknowledgeAlertCommand request,
        CancellationToken cancellationToken)
    {
        var existing = await _repository.GetAlertByIdAsync(request.AlertId, cancellationToken);
        if (existing is null)
        {
            return CommandResult<AlertEvent>.NotFound("alert not found");
        }
        if (existing.Status == AlertState.Resolved)
        {
            return CommandResult<AlertEvent>.Conflict("cannot acknowledge a resolved alert");
        }
        if (existing.Status == AlertState.Acknowledged)
        {
            return CommandResult<AlertEvent>.Success(existing);
        }

        var actor = string.IsNullOrWhiteSpace(request.AcknowledgedBy)
            ? "operator"
            : request.AcknowledgedBy.Trim();
        var updated = await _repository.UpdateAlertStatusAsync(
            request.AlertId,
            AlertState.Acknowledged,
            DateTimeOffset.UtcNow,
            actor,
            cancellationToken);

        if (updated is null)
        {
            return CommandResult<AlertEvent>.NotFound("alert not found");
        }

        _broadcaster.Publish(new SseMessage(
            "alert",
            updated.HostId,
            JsonSerializer.Serialize(updated, JsonOptions)));

        return CommandResult<AlertEvent>.Success(updated);
    }
}
