using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using SysPulse.Api.Contracts;
using SysPulse.Api.Security;
using SysPulse.Api.Streaming;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;
using SysPulse.Infrastructure.Persistence;
using SysPulse.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 256 * 1024;
});

var jsonOptions = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    Converters = { new JsonStringEnumConverter() }
};

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("SysPulseCors", policy =>
    {
        var raw = builder.Configuration["SYSPULSE_CORS_ORIGINS"]
            ?? "http://127.0.0.1:3190,http://localhost:3190";
        var origins = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (origins.Length > 0)
        {
            policy.WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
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

builder.Services.AddSingleton<ITelemetryRepository>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    var path = cfg["SYSPULSE_DB_PATH"]
        ?? Path.Combine(AppContext.BaseDirectory, "data", "syspulse.db");
    return new SqliteTelemetryRepository(path);
});
builder.Services.AddSingleton<AlertEngine>();
builder.Services.AddSingleton<TelemetryBroadcaster>();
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
        sp.GetRequiredService<ITelemetryRepository>(),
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

app.UseCors("SysPulseCors");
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
            && path.StartsWithSegments("/api/v1/rules", StringComparison.OrdinalIgnoreCase));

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

app.MapGet("/health", async (ITelemetryRepository repository, CancellationToken ct) =>
{
    var health = await repository.GetHealthAsync(ct);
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
    ITelemetryRepository repository,
    AlertEngine alertEngine,
    TelemetryBroadcaster broadcaster,
    CancellationToken ct) =>
{
    var validationError = ValidateSample(sample);
    if (validationError is not null)
    {
        return Results.BadRequest(new { error = validationError });
    }

    await repository.SaveSampleAsync(sample, ct);
    broadcaster.Publish(new SseMessage(
        "telemetry",
        sample.Host.HostId,
        JsonSerializer.Serialize(sample, jsonOptions)));

    var rules = await repository.GetRulesAsync(ct);
    var emittedAlerts = alertEngine.Evaluate(sample, rules);
    foreach (var alert in emittedAlerts)
    {
        await repository.SaveAlertEventAsync(alert, ct);
        broadcaster.Publish(new SseMessage(
            "alert",
            alert.HostId,
            JsonSerializer.Serialize(alert, jsonOptions)));
    }

    return Results.Accepted(
        $"/api/v1/metrics/latest?hostId={Uri.EscapeDataString(sample.Host.HostId)}",
        new IngestResponse { Accepted = true, AlertsEmitted = emittedAlerts.Count });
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

app.MapGet("/api/v1/metrics/latest", async (
    ITelemetryRepository repository,
    string? hostId,
    CancellationToken ct) =>
{
    var sample = await repository.GetLatestSampleAsync(hostId, ct);
    return sample is null
        ? Results.NotFound(new { error = "no telemetry samples ingested yet" })
        : Results.Ok(sample);
})
.RequireRateLimiting("read");

app.MapGet("/api/v1/metrics/history", async (
    ITelemetryRepository repository,
    string? window,
    int? maxPoints,
    string? hostId,
    CancellationToken ct) =>
{
    var duration = window?.Trim().ToLowerInvariant() switch
    {
        "15m" => TimeSpan.FromMinutes(15),
        "1h" => TimeSpan.FromHours(1),
        "6h" => TimeSpan.FromHours(6),
        _ => TimeSpan.FromMinutes(5)
    };
    var since = DateTimeOffset.UtcNow - duration;
    var points = Math.Clamp(maxPoints ?? 180, 1, 1000);
    var history = await repository.GetHistoryAsync(since, points, hostId, ct);
    return Results.Ok(history);
})
.RequireRateLimiting("read");

app.MapGet("/api/v1/alerts", async (
    ITelemetryRepository repository,
    string? status,
    int? limit,
    CancellationToken ct) =>
{
    var activeOnly = string.Equals(status, "active", StringComparison.OrdinalIgnoreCase);
    var alerts = await repository.GetAlertsAsync(activeOnly, Math.Clamp(limit ?? 50, 1, 500), ct);
    return Results.Ok(alerts);
})
.RequireRateLimiting("read");

app.MapGet("/api/v1/rules", async (ITelemetryRepository repository, CancellationToken ct) =>
{
    var rules = await repository.GetRulesAsync(ct);
    return Results.Ok(rules);
})
.RequireRateLimiting("read");

app.MapPost("/api/v1/rules", async (
    UpsertRuleRequest request,
    ITelemetryRepository repository,
    CancellationToken ct) =>
{
    var validationError = ValidateRuleRequest(request);
    if (validationError is not null)
    {
        return Results.BadRequest(new { error = validationError });
    }

    var rule = new AlertRule
    {
        Id = $"rule-{Guid.NewGuid():N}"[..17],
        Name = request.Name.Trim(),
        Metric = request.Metric.Trim(),
        Operator = request.Operator,
        Threshold = request.Threshold,
        Severity = request.Severity,
        ForSeconds = request.ForSeconds,
        CooldownSeconds = request.CooldownSeconds,
        Enabled = request.Enabled
    };

    await repository.UpsertRuleAsync(rule, ct);
    return Results.Created($"/api/v1/rules/{rule.Id}", rule);
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapPut("/api/v1/rules/{id}", async (
    string id,
    UpsertRuleRequest request,
    ITelemetryRepository repository,
    AlertEngine alertEngine,
    CancellationToken ct) =>
{
    var validationError = ValidateRuleRequest(request);
    if (validationError is not null)
    {
        return Results.BadRequest(new { error = validationError });
    }

    var existing = await repository.GetRuleByIdAsync(id, ct);
    if (existing is null)
    {
        return Results.NotFound(new { error = "rule not found" });
    }

    var updated = new AlertRule
    {
        Id = existing.Id,
        Name = request.Name.Trim(),
        Metric = request.Metric.Trim(),
        Operator = request.Operator,
        Threshold = request.Threshold,
        Severity = request.Severity,
        ForSeconds = request.ForSeconds,
        CooldownSeconds = request.CooldownSeconds,
        Enabled = request.Enabled
    };

    await repository.UpsertRuleAsync(updated, ct);
    if (existing.Metric != updated.Metric
        || existing.Operator != updated.Operator
        || Math.Abs(existing.Threshold - updated.Threshold) > double.Epsilon
        || existing.Enabled != updated.Enabled)
    {
        alertEngine.ForgetRule(updated.Id);
    }
    return Results.Ok(updated);
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.MapDelete("/api/v1/rules/{id}", async (
    string id,
    ITelemetryRepository repository,
    AlertEngine alertEngine,
    CancellationToken ct) =>
{
    var deleted = await repository.DeleteRuleAsync(id, ct);
    if (!deleted)
    {
        return Results.NotFound(new { error = "rule not found" });
    }

    alertEngine.ForgetRule(id);
    return Results.NoContent();
})
.AddEndpointFilter(apiKeyFilter)
.RequireRateLimiting("ingest");

app.Run();

static string? ValidateSample(TelemetrySample sample)
{
    if (sample.SchemaVersion != 1)
    {
        return "unsupported schema_version (expected 1)";
    }
    if (sample.Host is null || sample.Cpu is null || sample.Memory is null || sample.Load is null
        || sample.Disks is null || sample.Networks is null || sample.Thermals is null)
    {
        return "telemetry sections must not be null";
    }
    if (sample.TimestampUtc > DateTimeOffset.UtcNow.AddMinutes(5))
    {
        return "timestamp_utc cannot be more than 5 minutes in the future";
    }
    if (string.IsNullOrWhiteSpace(sample.Host.HostId) || sample.Host.HostId.Length > 128)
    {
        return "invalid host.host_id";
    }
    if (sample.Host.Hostname is null || sample.Host.KernelRelease is null
        || sample.Host.Hostname.Length > 255 || sample.Host.KernelRelease.Length > 128)
    {
        return "host metadata exceeds maximum length";
    }
    if (!double.IsFinite(sample.Cpu.TotalPercent) || sample.Cpu.TotalPercent < 0 || sample.Cpu.TotalPercent > 100.01)
    {
        return "invalid cpu.total_percent";
    }
    if (!double.IsFinite(sample.Memory.UsedPercent) || sample.Memory.UsedPercent < 0 || sample.Memory.UsedPercent > 100.01)
    {
        return "invalid memory.used_percent";
    }
    if (!double.IsFinite(sample.Load.OneMin) || sample.Load.OneMin < 0)
    {
        return "invalid load.one_min";
    }
    if (sample.Cpu.Cores is null || sample.Cpu.Cores.Count > 512
        || sample.Disks.Count > 128 || sample.Networks.Count > 128 || sample.Thermals.Count > 256)
    {
        return "telemetry collection exceeds maximum allowed cardinality";
    }
    if (sample.Cpu.Cores.Any(c => c is null || !double.IsFinite(c.TotalPercent)
            || c.TotalPercent < 0 || c.TotalPercent > 100.01))
    {
        return "invalid cpu core metric";
    }
    if (sample.Disks.Any(d => d is null || !double.IsFinite(d.ReadBytesPerSec) || d.ReadBytesPerSec < 0
            || !double.IsFinite(d.WriteBytesPerSec) || d.WriteBytesPerSec < 0))
    {
        return "invalid disk throughput metric";
    }
    if (sample.Networks.Any(n => n is null || !double.IsFinite(n.RxBytesPerSec) || n.RxBytesPerSec < 0
            || !double.IsFinite(n.TxBytesPerSec) || n.TxBytesPerSec < 0))
    {
        return "invalid network throughput metric";
    }
    if (sample.Thermals.Any(t => t is null || !double.IsFinite(t.TempCelsius)))
    {
        return "invalid thermal sensor metric";
    }
    return null;
}

static string? ValidateRuleRequest(UpsertRuleRequest request)
{
    if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 120)
    {
        return "rule name must be between 1 and 120 characters";
    }
    if (request.Metric is null || !AlertEngine.SupportedMetrics.Contains(request.Metric.Trim()))
    {
        return $"unsupported metric '{request.Metric}'";
    }
    if (!Enum.IsDefined(request.Operator))
    {
        return "invalid alert operator";
    }
    if (!Enum.IsDefined(request.Severity))
    {
        return "invalid alert severity";
    }
    if (!double.IsFinite(request.Threshold))
    {
        return "threshold must be a finite number";
    }
    if (request.ForSeconds < 0 || request.ForSeconds > 86400)
    {
        return "for_seconds must be between 0 and 86400";
    }
    if (request.CooldownSeconds < 0 || request.CooldownSeconds > 86400)
    {
        return "cooldown_seconds must be between 0 and 86400";
    }
    return null;
}

/// <summary>
/// Public entry point marker enabling <c>WebApplicationFactory&lt;Program&gt;</c> integration tests.
/// </summary>
public partial class Program;
