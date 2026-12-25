using MediatR;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;

namespace SysPulse.Application.Queries;

/// <summary>
/// Query listing alert events filtered by status (<c>active</c>, <c>acknowledged</c>, <c>resolved</c>, or <c>all</c>).
/// </summary>
public sealed record GetAlertsQuery(string? Status = "all", int? Limit = 50)
    : IRequest<IReadOnlyList<AlertEvent>>;

/// <summary>Handles <see cref="GetAlertsQuery"/>.</summary>
public sealed class GetAlertsQueryHandler : IRequestHandler<GetAlertsQuery, IReadOnlyList<AlertEvent>>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new alerts query handler.</summary>
    public GetAlertsQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AlertEvent>> Handle(GetAlertsQuery request, CancellationToken cancellationToken) =>
        _repository.GetAlertsAsync(request.Status, Math.Clamp(request.Limit ?? 50, 1, 500), cancellationToken);
}
