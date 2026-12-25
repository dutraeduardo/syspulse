using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.RateLimiting;
using SysPulse.Api.Contracts;
using SysPulse.Api.Security;
using SysPulse.Application;
using SysPulse.Application.Abstractions;
using SysPulse.Application.Commands;
using SysPulse.Application.Queries;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;
using SysPulse.Infrastructure.Alerts;
using SysPulse.Infrastructure.Persistence;
using SysPulse.Infrastructure.Services;
using SysPulse.Infrastructure.Streaming;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 256 * 1024;
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("ingest", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("read", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 240,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddSysPulseApplication();

builder.Services.AddSingleton<ITelemetryRepository>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    var path = cfg["SYSPULSE_DB_PATH"]
        ?? Path.Combine(AppContext.BaseDirectory, "data", "syspulse.db");
    return new SqliteTelemetryRepository(path);
});
builder.Services.AddSingleton<AlertEngine>();
builder.Services.AddSingleton<IAlertEngine>(sp => sp.GetRequiredService<AlertEngine>());
builder.Services.AddSingleton<TelemetryBroadcaster>();
builder.Services.AddSingleton<ITelemetryBroadcaster>(sp => sp.GetRequiredService<TelemetryBroadcaster>());
builder.Services.AddSingleton(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    return new ApiKeyEndpointFilter(cfg["SYSPULSE_API_KEY"]);
});
builder.Services.AddHostedService(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    var hours = int.TryParse(cfg["SYSPULSE_RETENTION_HOURS"], out var rh) ? rh : 24;
    return new RetentionBackgroundService(
        sp.GetRequiredService<IServiceScopeFactory>(),
        hours,
        sp.GetRequiredService<ILogger<RetentionBackgroundService>>());
});

var app = builder.Build();

var repo = app.Services.GetRequiredService<ITelemetryRepository>();
await repo.InitializeAsync();

var apiKey = app.Configuration["SYSPULSE_API_KEY"];
if (string.IsNullOrWhiteSpace(apiKey))
{
    app.Logger.LogWarning("SYSPULSE_API_KEY is not set; write endpoints will fail closed with HTTP 503.");
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseRateLimiter();

var apiKeyFilter = app.Services.GetRequiredService<ApiKeyEndpointFilter>();

// Enforce X-Api-Key authentication BEFORE request body JSON deserialization/model binding
// so unauthenticated malformed payloads always return 401/503 instead of 400.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    var method = context.Request.Method;
    var isProtectedWrite =
        (HttpMethods.IsPost(method) && path.Equals("/api/v1/ingest", StringComparison.OrdinalIgnoreCase)) ||
        ((HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsDelete(method))
            && path.StartsWithSegments("/api/v1/rules", StringComparison.OrdinalIgnoreCase)) ||
        (HttpMethods.IsPut(method) && path.Equals("/api/v1/thresholds", StringComparison.OrdinalIgnoreCase)) ||
        (HttpMethods.IsPost(method) && path.StartsWithSegments("/api/v1/alerts", StringComparison.OrdinalIgnoreCase)
            && (path.Value?.EndsWith("/ack", StringComparison.OrdinalIgnoreCase) == true
                || path.Value?.EndsWith("/resolve", StringComparison.OrdinalIgnoreCase) == true));

    if (isProtectedWrite)
    {
        var errorResult = apiKeyFilter.ValidateRequest(context.Request);
        if (errorResult is not null)
        {
            await errorResult.ExecuteAsync(context);
            return;
        }
    }

    await next();
});

// Convert FluentValidation pipeline failures to deterministic HTTP 400 responses.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (ValidationException ex)
    {
        var message = ex.Errors.FirstOrDefault()?.ErrorMessage ?? "validation failed";
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
});

app.MapGet("/health", async (ISender sender, CancellationToken ct) =>
{
    var health = await sender.Send(new GetHealthQuery(), ct);
    var agentStatus = health.LastSampleUtc switch
    {
        null => "waiting",
        var ts when (DateTimeOffset.UtcNow - ts.Value).TotalSeconds <= 5 => "live",
        _ => "stale"
    };
    return Results.Ok(new HealthResponse
    {
        Status = "ok",
        Database = health.Database,
        ActiveHosts = health.ActiveHosts,
        LastSampleUtc = health.LastSampleUtc,
        AgentStatus = agentStatus,
        SchemaVersion = 1
    });
});

app.MapPost("/api/v1/ingest", async (
    TelemetrySample sample,
    ISender sender,
    CancellationToken ct) =>
{
    var result = await sender.Send(new IngestTelemetryCommand(sample), ct);
    return Results.Accepted(
        $"/api/v1/metrics/latest?hostId={Uri.EscapeDataString(result.HostId)}",
        new IngestResponse { Accepted = result.Accepted, AlertsEmitted = result.AlertsEmitted });
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapGet("/api/v1/stream", async (
    HttpContext context,
    TelemetryBroadcaster broadcaster,
    string? hostId,
    CancellationToken ct) =>
{
    var subscription = broadcaster.TrySubscribe(hostId);
    if (subscription is null)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.Response.WriteAsJsonAsync(new { error = "maximum SSE subscriber limit reached" }, ct);
        return;
    }

    context.Response.Headers.ContentType = "text/event-stream";
    context.Response.Headers.CacheControl = "no-cache";
    context.Response.Headers["X-Accel-Buffering"] = "no";

    var (subId, reader) = subscription.Value;
    try
    {
        await context.Response.WriteAsync(": connected\n\n", ct);
        await context.Response.Body.FlushAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            heartbeatCts.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                if (await reader.WaitToReadAsync(heartbeatCts.Token))
                {
                    while (reader.TryRead(out var msg))
                    {
                        await context.Response.WriteAsync(
                            $"event: {msg.EventType}\ndata: {msg.JsonData}\n\n",
                            ct);
                    }
                    await context.Response.Body.FlushAsync(ct);
                }
                else
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await context.Response.WriteAsync(": ping\n\n", ct);
                await context.Response.Body.FlushAsync(ct);
            }
        }
    }
    catch (OperationCanceledException)
    {
        // Client disconnected cleanly.
    }
    catch (IOException)
    {
        // Client closed the socket abruptly during a write or heartbeat.
    }
    finally
    {
        broadcaster.Unsubscribe(subId);
    }
});

app.MapGet("/api/v1/hosts", async (ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new GetHostsQuery(), ct)))
.RequireRateLimiting("read");

app.MapGet("/api/v1/metrics/latest", async (
    ISender sender,
    string? hostId,
    CancellationToken ct) =>
{
    var sample = await sender.Send(new GetLatestMetricsQuery(hostId), ct);
    return sample is null
        ? Results.NotFound(new { error = "no telemetry samples ingested yet" })
        : Results.Ok(sample);
})
.RequireRateLimiting("read");

app.MapGet("/api/v1/metrics/history", async (
    ISender sender,
    string? window,
    int? maxPoints,
    string? hostId,
    CancellationToken ct) =>
    Results.Ok(await sender.Send(new GetMetricsHistoryQuery(window, maxPoints, hostId), ct)))
.RequireRateLimiting("read");

app.MapGet("/api/v1/alerts", async (
    ISender sender,
    string? status,
    int? limit,
    CancellationToken ct) =>
    Results.Ok(await sender.Send(new GetAlertsQuery(status, limit), ct)))
.RequireRateLimiting("read");

app.MapPost("/api/v1/alerts/{id}/ack", async (
    string id,
    AcknowledgeAlertRequest? request,
    ISender sender,
    CancellationToken ct) =>
{
    var result = await sender.Send(new AcknowledgeAlertCommand(id, request?.AcknowledgedBy), ct);
    return result.Status switch
    {
        CommandStatus.Ok => Results.Ok(result.Value),
        CommandStatus.NotFound => Results.NotFound(new { error = result.Error }),
        CommandStatus.Conflict => Results.Conflict(new { error = result.Error }),
        _ => Results.BadRequest(new { error = result.Error })
    };
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapPost("/api/v1/alerts/{id}/resolve", async (
    string id,
    ISender sender,
    CancellationToken ct) =>
{
    var result = await sender.Send(new ResolveAlertCommand(id), ct);
    return result.Status switch
    {
        CommandStatus.Ok => Results.Ok(result.Value),
        CommandStatus.NotFound => Results.NotFound(new { error = result.Error }),
        _ => Results.BadRequest(new { error = result.Error })
    };
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapGet("/api/v1/thresholds", async (ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new GetAlertThresholdsQuery(), ct)))
.RequireRateLimiting("read");

app.MapPut("/api/v1/thresholds", async (
    UpdateThresholdsRequest request,
    ISender sender,
    CancellationToken ct) =>
{
    var updated = await sender.Send(
        new UpdateAlertThresholdsCommand(new AlertThresholds
        {
            CpuPercent = request.CpuPercent,
            MemoryPercent = request.MemoryPercent,
            TempCelsius = request.TempCelsius,
            DiskPercent = request.DiskPercent
        }),
        ct);
    return Results.Ok(updated);
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapGet("/api/v1/rules", async (ISender sender, CancellationToken ct) =>
    Results.Ok(await sender.Send(new GetAlertRulesQuery(), ct)))
.RequireRateLimiting("read");

app.MapPost("/api/v1/rules", async (
    UpsertRuleRequest request,
    ISender sender,
    CancellationToken ct) =>
{
    var rule = await sender.Send(
        new CreateAlertRuleCommand(new RuleDefinition(
            request.Name,
            request.Metric,
            request.Operator,
            request.Threshold,
            request.Severity,
            request.ForSeconds,
            request.CooldownSeconds,
            request.Enabled)),
        ct);
    return Results.Created($"/api/v1/rules/{rule.Id}", rule);
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapPut("/api/v1/rules/{id}", async (
    string id,
    UpsertRuleRequest request,
    ISender sender,
    CancellationToken ct) =>
{
    var result = await sender.Send(
        new UpdateAlertRuleCommand(
            id,
            new RuleDefinition(
                request.Name,
                request.Metric,
                request.Operator,
                request.Threshold,
                request.Severity,
                request.ForSeconds,
                request.CooldownSeconds,
                request.Enabled)),
        ct);
    return result.Status == CommandStatus.Ok
        ? Results.Ok(result.Value)
        : Results.NotFound(new { error = result.Error });
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapDelete("/api/v1/rules/{id}", async (
    string id,
    ISender sender,
    CancellationToken ct) =>
{
    var result = await sender.Send(new DeleteAlertRuleCommand(id), ct);
    return result.Status == CommandStatus.Ok
        ? Results.NoContent()
        : Results.NotFound(new { error = result.Error });
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.Run();

/// <summary>
/// Public entry point marker enabling <c>WebApplicationFactory&lt;Program&gt;</c> integration tests.
/// </summary>
public partial class Program;
