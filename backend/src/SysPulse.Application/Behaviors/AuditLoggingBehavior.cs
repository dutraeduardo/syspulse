using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;

namespace SysPulse.Application.Behaviors;

/// <summary>
/// MediatR pipeline behavior recording structured audit telemetry for commands and queries without logging payloads or secrets.
/// </summary>
public sealed class AuditLoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ILogger<AuditLoggingBehavior<TRequest, TResponse>> _logger;

    /// <summary>Creates a new audit logging behavior.</summary>
    public AuditLoggingBehavior(ILogger<AuditLoggingBehavior<TRequest, TResponse>> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        var sw = Stopwatch.StartNew();
        try
        {
            var response = await next();
            sw.Stop();
            if (requestName.EndsWith("Command", StringComparison.Ordinal))
            {
                _logger.LogInformation("Executed {RequestName} in {ElapsedMs} ms", requestName, sw.ElapsedMilliseconds);
            }
            else
            {
                _logger.LogDebug("Executed {RequestName} in {ElapsedMs} ms", requestName, sw.ElapsedMilliseconds);
            }
            return response;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogWarning(
                "Failed {RequestName} after {ElapsedMs} ms ({ExceptionType})",
                requestName,
                sw.ElapsedMilliseconds,
                ex.GetType().Name);
            throw;
        }
    }
}
