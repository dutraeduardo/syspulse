using MediatR;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;

namespace SysPulse.Application.Queries;

/// <summary>
/// Query retrieving chronologically ordered downsampled telemetry samples for a window (<c>1m</c>, <c>5m</c>, <c>15m</c>, <c>1h</c>, <c>6h</c>).
/// </summary>
public sealed record GetMetricsHistoryQuery(string? Window = "5m", int? MaxPoints = 180, string? HostId = null)
    : IRequest<IReadOnlyList<TelemetrySample>>;

/// <summary>Handles <see cref="GetMetricsHistoryQuery"/>.</summary>
public sealed class GetMetricsHistoryQueryHandler
    : IRequestHandler<GetMetricsHistoryQuery, IReadOnlyList<TelemetrySample>>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new metrics-history query handler.</summary>
    public GetMetricsHistoryQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TelemetrySample>> Handle(
        GetMetricsHistoryQuery request,
        CancellationToken cancellationToken)
    {
        var duration = request.Window?.Trim().ToLowerInvariant() switch
        {
            "1m" => TimeSpan.FromMinutes(1),
            "15m" => TimeSpan.FromMinutes(15),
            "1h" => TimeSpan.FromHours(1),
            "6h" => TimeSpan.FromHours(6),
            _ => TimeSpan.FromMinutes(5)
        };
        var since = DateTimeOffset.UtcNow - duration;
        var points = Math.Clamp(request.MaxPoints ?? 180, 1, 1000);
        return _repository.GetHistoryAsync(since, points, request.HostId, cancellationToken);
    }
}
