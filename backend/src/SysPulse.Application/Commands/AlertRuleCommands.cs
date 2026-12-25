using FluentValidation;
using MediatR;
using SysPulse.Application.Abstractions;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Commands;

/// <summary>
/// Shared fields required to create or update an alert rule.
/// </summary>
public sealed record RuleDefinition(
    string Name,
    string Metric,
    AlertOperator Operator,
    double Threshold,
    AlertSeverity Severity,
    int ForSeconds,
    int CooldownSeconds,
    bool Enabled = true);

/// <summary>Command creating a new alert rule.</summary>
public sealed record CreateAlertRuleCommand(RuleDefinition Rule) : IRequest<AlertRule>;

/// <summary>Command updating an existing alert rule.</summary>
public sealed record UpdateAlertRuleCommand(string Id, RuleDefinition Rule) : IRequest<CommandResult<AlertRule>>;

/// <summary>Command deleting an alert rule.</summary>
public sealed record DeleteAlertRuleCommand(string Id) : IRequest<CommandResult<bool>>;

/// <summary>Reusable validator for <see cref="RuleDefinition"/>.</summary>
public sealed class RuleDefinitionValidator : AbstractValidator<RuleDefinition>
{
    /// <summary>Configures rule definition validation rules.</summary>
    public RuleDefinitionValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .Must(n => n is not null && n.Trim().Length is >= 1 and <= 120)
            .WithMessage("rule name must be between 1 and 120 characters");
        RuleFor(x => x.Metric)
            .NotNull()
            .Must(m => m is not null && AlertMetrics.Supported.Contains(m.Trim()))
            .WithMessage(x => $"unsupported metric '{x.Metric}'");
        RuleFor(x => x.Operator)
            .IsInEnum()
            .WithMessage("invalid alert operator");
        RuleFor(x => x.Severity)
            .IsInEnum()
            .WithMessage("invalid alert severity");
        RuleFor(x => x.Threshold)
            .Must(double.IsFinite)
            .WithMessage("threshold must be a finite number");
        RuleFor(x => x.ForSeconds)
            .InclusiveBetween(0, 86400)
            .WithMessage("for_seconds must be between 0 and 86400");
        RuleFor(x => x.CooldownSeconds)
            .InclusiveBetween(0, 86400)
            .WithMessage("cooldown_seconds must be between 0 and 86400");
    }
}

/// <summary>Validates <see cref="CreateAlertRuleCommand"/>.</summary>
public sealed class CreateAlertRuleCommandValidator : AbstractValidator<CreateAlertRuleCommand>
{
    /// <summary>Configures validation rules.</summary>
    public CreateAlertRuleCommandValidator()
    {
        RuleFor(x => x.Rule).NotNull().SetValidator(new RuleDefinitionValidator());
    }
}

/// <summary>Validates <see cref="UpdateAlertRuleCommand"/>.</summary>
public sealed class UpdateAlertRuleCommandValidator : AbstractValidator<UpdateAlertRuleCommand>
{
    /// <summary>Configures validation rules.</summary>
    public UpdateAlertRuleCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Rule).NotNull().SetValidator(new RuleDefinitionValidator());
    }
}

/// <summary>Handles <see cref="CreateAlertRuleCommand"/>.</summary>
public sealed class CreateAlertRuleCommandHandler : IRequestHandler<CreateAlertRuleCommand, AlertRule>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new create-rule handler.</summary>
    public CreateAlertRuleCommandHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public async Task<AlertRule> Handle(CreateAlertRuleCommand request, CancellationToken cancellationToken)
    {
        var def = request.Rule;
        var rule = new AlertRule
        {
            Id = $"rule-{Guid.NewGuid():N}"[..17],
            Name = def.Name.Trim(),
            Metric = def.Metric.Trim(),
            Operator = def.Operator,
            Threshold = def.Threshold,
            Severity = def.Severity,
            ForSeconds = def.ForSeconds,
            CooldownSeconds = def.CooldownSeconds,
            Enabled = def.Enabled
        };
        await _repository.UpsertRuleAsync(rule, cancellationToken);
        return rule;
    }
}

/// <summary>Handles <see cref="UpdateAlertRuleCommand"/>.</summary>
public sealed class UpdateAlertRuleCommandHandler : IRequestHandler<UpdateAlertRuleCommand, CommandResult<AlertRule>>
{
    private readonly ITelemetryRepository _repository;
    private readonly IAlertEngine _alertEngine;

    /// <summary>Creates a new update-rule handler.</summary>
    public UpdateAlertRuleCommandHandler(ITelemetryRepository repository, IAlertEngine alertEngine)
    {
        _repository = repository;
        _alertEngine = alertEngine;
    }

    /// <inheritdoc />
    public async Task<CommandResult<AlertRule>> Handle(UpdateAlertRuleCommand request, CancellationToken cancellationToken)
    {
        var existing = await _repository.GetRuleByIdAsync(request.Id, cancellationToken);
        if (existing is null)
        {
            return CommandResult<AlertRule>.NotFound("rule not found");
        }

        var def = request.Rule;
        var updated = new AlertRule
        {
            Id = existing.Id,
            Name = def.Name.Trim(),
            Metric = def.Metric.Trim(),
            Operator = def.Operator,
            Threshold = def.Threshold,
            Severity = def.Severity,
            ForSeconds = def.ForSeconds,
            CooldownSeconds = def.CooldownSeconds,
            Enabled = def.Enabled
        };

        await _repository.UpsertRuleAsync(updated, cancellationToken);
        if (existing.Metric != updated.Metric
            || existing.Operator != updated.Operator
            || Math.Abs(existing.Threshold - updated.Threshold) > double.Epsilon
            || existing.Enabled != updated.Enabled)
        {
            _alertEngine.ForgetRule(updated.Id);
        }

        return CommandResult<AlertRule>.Success(updated);
    }
}

/// <summary>Handles <see cref="DeleteAlertRuleCommand"/>.</summary>
public sealed class DeleteAlertRuleCommandHandler : IRequestHandler<DeleteAlertRuleCommand, CommandResult<bool>>
{
    private readonly ITelemetryRepository _repository;
    private readonly IAlertEngine _alertEngine;

    /// <summary>Creates a new delete-rule handler.</summary>
    public DeleteAlertRuleCommandHandler(ITelemetryRepository repository, IAlertEngine alertEngine)
    {
        _repository = repository;
        _alertEngine = alertEngine;
    }

    /// <inheritdoc />
    public async Task<CommandResult<bool>> Handle(DeleteAlertRuleCommand request, CancellationToken cancellationToken)
    {
        var deleted = await _repository.DeleteRuleAsync(request.Id, cancellationToken);
        if (!deleted)
        {
            return CommandResult<bool>.NotFound("rule not found");
        }

        _alertEngine.ForgetRule(request.Id);
        return CommandResult<bool>.Success(true);
    }
}
