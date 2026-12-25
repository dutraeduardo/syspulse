using System.Security.Cryptography;
using System.Text;

namespace SysPulse.Api.Security;

/// <summary>
/// Endpoint filter enforcing constant-time <c>X-Api-Key</c> authentication on write routes.
/// Fails closed whenever <c>SYSPULSE_API_KEY</c> is unset or empty.
/// </summary>
public sealed class ApiKeyEndpointFilter : IEndpointFilter
{
    /// <summary>HTTP header carrying the shared ingestion/management API key.</summary>
    public const string HeaderName = "X-Api-Key";

    private readonly byte[]? _expectedKeyBytes;

    /// <summary>
    /// Creates an API key filter using the configured secret value.
    /// </summary>
    public ApiKeyEndpointFilter(string? configuredApiKey)
    {
        if (!string.IsNullOrWhiteSpace(configuredApiKey))
        {
            _expectedKeyBytes = Encoding.UTF8.GetBytes(configuredApiKey.Trim());
        }
    }

    /// <summary>
    /// Validates the incoming request's <c>X-Api-Key</c> header in constant time.
    /// Returns <c>null</c> when authorized, or an HTTP error <see cref="IResult"/> otherwise.
    /// </summary>
    public IResult? ValidateRequest(HttpRequest request)
    {
        if (_expectedKeyBytes is null || _expectedKeyBytes.Length == 0)
        {
            return Results.Json(
                new { error = "write endpoints disabled: SYSPULSE_API_KEY is not configured" },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (!request.Headers.TryGetValue(HeaderName, out var providedValues) || providedValues.Count != 1)
        {
            return Results.Json(
                new { error = "missing or duplicate X-Api-Key header" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var provided = providedValues.ToString();
        if (string.IsNullOrEmpty(provided))
        {
            return Results.Json(
                new { error = "invalid X-Api-Key header" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided);
        if (!CryptographicOperations.FixedTimeEquals(_expectedKeyBytes, providedBytes))
        {
            return Results.Json(
                new { error = "invalid X-Api-Key header" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var error = ValidateRequest(context.HttpContext.Request);
        if (error is not null)
        {
            return error;
        }

        return await next(context);
    }
}
