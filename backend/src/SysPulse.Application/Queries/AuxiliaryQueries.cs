using MediatR;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Queries;

/// <summary>Query listing all configured alert rules.</summary>
public sealed record GetAlertRulesQuery : IRequest<IReadOnlyList<AlertRule>>;

/// <summary>Query reading simplified core alert thresholds (CPU, RAM, Temp, Disk).</summary>
public sealed record GetAlertThresholdsQuery : IRequest<AlertThresholds>;

/// <summary>Query reporting repository health and agent liveness.</summary>
public sealed record GetHealthQuery : IRequest<RepositoryHealth>;

/// <summary>Handles <see cref="GetAlertRulesQuery"/>.</summary>
public sealed class GetAlertRulesQueryHandler : IRequestHandler<GetAlertRulesQuery, IReadOnlyList<AlertRule>>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new alert rules query handler.</summary>
    public GetAlertRulesQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AlertRule>> Handle(GetAlertRulesQuery request, CancellationToken cancellationToken) =>
        _repository.GetRulesAsync(cancellationToken);
}

/// <summary>Handles <see cref="GetAlertThresholdsQuery"/>.</summary>
public sealed class GetAlertThresholdsQueryHandler : IRequestHandler<GetAlertThresholdsQuery, AlertThresholds>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new thresholds query handler.</summary>
    public GetAlertThresholdsQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<AlertThresholds> Handle(GetAlertThresholdsQuery request, CancellationToken cancellationToken) =>
        _repository.GetThresholdsAsync(cancellationToken);
}

/// <summary>Handles <see cref="GetHealthQuery"/>.</summary>
public sealed class GetHealthQueryHandler : IRequestHandler<GetHealthQuery, RepositoryHealth>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new health query handler.</summary>
    public GetHealthQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<RepositoryHealth> Handle(GetHealthQuery request, CancellationToken cancellationToken) =>
        _repository.GetHealthAsync(cancellationToken);
}
