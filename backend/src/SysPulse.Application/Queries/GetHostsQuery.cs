using MediatR;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;

namespace SysPulse.Application.Queries;

/// <summary>Query listing all distinct monitored hosts.</summary>
public sealed record GetHostsQuery : IRequest<IReadOnlyList<HostSummary>>;

/// <summary>Handles <see cref="GetHostsQuery"/>.</summary>
public sealed class GetHostsQueryHandler : IRequestHandler<GetHostsQuery, IReadOnlyList<HostSummary>>
{
    private readonly ITelemetryRepository _repository;

    /// <summary>Creates a new hosts query handler.</summary>
    public GetHostsQueryHandler(ITelemetryRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<HostSummary>> Handle(GetHostsQuery request, CancellationToken cancellationToken) =>
        _repository.GetHostsAsync(cancellationToken);
}
