using MediatR;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;

namespace SysPulse.Application.Queries;

/// <summary>Query retrieving the latest telemetry sample, optionally scoped to one host.</summary>
public sealed record GetLatestMetricsQuery(string? HostId = null) : IRequest<TelemetrySample?>;

/// <summary>Handles <see cref="GetLatestMetricsQuery"/>.</summary>
public sealed class GetLatestMetricsQueryHandler : IRequestHandler<GetLatestMetricsQuery, TelemetrySample?>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new latest-metrics query handler.</summary>
    public GetLatestMetricsQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<TelemetrySample?> Handle(GetLatestMetricsQuery request, CancellationToken cancellationToken) =>
        _repository.GetLatestSampleAsync(request.HostId, cancellationToken);
}
