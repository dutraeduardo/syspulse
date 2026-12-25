using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Models;
using SysPulse.Infrastructure.Streaming;
using Xunit;

namespace SysPulse.Tests;

public sealed class ApiIntegrationTests : IDisposable
{
    private const string TestApiKey = "unit-test-ephemeral-key-not-a-secret";
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"syspulse_api_test_{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<Program> _factory;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    public ApiIntegrationTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["SYSPULSE_API_KEY"] = TestApiKey,
                    ["SYSPULSE_DB_PATH"] = _dbPath,
                    ["SYSPULSE_RETENTION_HOURS"] = "24"
                });
            });
        });
    }

    [Fact]
    public async Task RejectsUnauthorized_IngestsValid_ManagesAlertsAndThresholds_AndStreamsSse()
    {
        using var client = _factory.CreateClient();

        var healthRes = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthRes.StatusCode);
        Assert.Equal("nosniff", healthRes.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", healthRes.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", healthRes.Headers.GetValues("Referrer-Policy").Single());

        var sample = TestSamples.Create(DateTimeOffset.UtcNow, cpuTotal: 96.5);

        // Unauthenticated writes -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/ingest", sample, JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/api/v1/thresholds", new
        {
            cpu_percent = 70.0, memory_percent = 80.0, temp_celsius = 75.0, disk_percent = 85.0
        }, JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/v1/alerts/abc/ack", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/v1/alerts/abc/resolve", null)).StatusCode);

        // Wrong API key -> 401
        using var wrongReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(sample, options: JsonOptions)
        };
        wrongReq.Headers.Add("X-Api-Key", "wrong-key");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(wrongReq)).StatusCode);

        // Update thresholds via authorized PUT
        using var threshReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/thresholds")
        {
            Content = JsonContent.Create(new
            {
                cpu_percent = 80.0,
                memory_percent = 82.0,
                temp_celsius = 79.0,
                disk_percent = 88.0
            }, options: JsonOptions)
        };
        threshReq.Headers.Add("X-Api-Key", TestApiKey);
        var threshRes = await client.SendAsync(threshReq);
        Assert.Equal(HttpStatusCode.OK, threshRes.StatusCode);
        var updatedThresholds = await threshRes.Content.ReadFromJsonAsync<AlertThresholds>(JsonOptions);
        Assert.NotNull(updatedThresholds);
        Assert.Equal(80.0, updatedThresholds.CpuPercent);

        // Create immediate alert rule (for_seconds: 0)
        using var createRuleReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rules")
        {
            Content = JsonContent.Create(new
            {
                name = "Immediate CPU Test",
                metric = "cpu.total_percent",
                @operator = "Gt",
                threshold = 90.0,
                severity = "Critical",
                for_seconds = 0,
                cooldown_seconds = 0,
                enabled = true
            }, options: JsonOptions)
        };
        createRuleReq.Headers.Add("X-Api-Key", TestApiKey);
        var createdRuleRes = await client.SendAsync(createRuleReq);
        Assert.Equal(HttpStatusCode.Created, createdRuleRes.StatusCode);
        var createdRule = await createdRuleRes.Content.ReadFromJsonAsync<AlertRule>(JsonOptions);
        Assert.NotNull(createdRule);

        // Open SSE stream before ingesting
        using var sseCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var sseReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/stream");
        using var sseRes = await client.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        Assert.Equal("text/event-stream", sseRes.Content.Headers.ContentType?.MediaType);
        await using var sseStream = await sseRes.Content.ReadAsStreamAsync(sseCts.Token);
        using var sseReader = new StreamReader(sseStream);
        Assert.Equal(": connected", await sseReader.ReadLineAsync(sseCts.Token));

        // Valid ingest -> 202 Accepted and emits active alert
        using var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(sample, options: JsonOptions)
        };
        ingestReq.Headers.Add("X-Api-Key", TestApiKey);
        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(ingestReq)).StatusCode);

        var sawTelemetryEvent = false;
        for (var i = 0; i < 8; i++)
        {
            var line = await sseReader.ReadLineAsync(sseCts.Token);
            if (line == "event: telemetry")
            {
                sawTelemetryEvent = true;
                break;
            }
        }
        Assert.True(sawTelemetryEvent);

        // Hosts endpoint lists the ingested host
        var hosts = await client.GetFromJsonAsync<List<HostSummary>>("/api/v1/hosts", JsonOptions);
        Assert.NotNull(hosts);
        Assert.Contains(hosts, h => h.HostId == "test-host");

        // Latest sample and 1m history
        var latest = await client.GetFromJsonAsync<TelemetrySample>("/api/v1/metrics/latest", JsonOptions);
        Assert.NotNull(latest);
        Assert.Equal(96.5, latest.Cpu.TotalPercent);

        var history1m = await client.GetFromJsonAsync<List<TelemetrySample>>("/api/v1/metrics/history?window=1m", JsonOptions);
        Assert.NotNull(history1m);
        Assert.NotEmpty(history1m);

        // Active alert -> Ack -> Resolve
        var alerts = await client.GetFromJsonAsync<List<AlertEvent>>("/api/v1/alerts?status=active", JsonOptions);
        Assert.NotNull(alerts);
        var activeAlert = Assert.Single(alerts, a => a.RuleId == createdRule.Id);
        Assert.Equal(AlertState.Active, activeAlert.Status);

        using var ackReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/alerts/{activeAlert.Id}/ack")
        {
            Content = JsonContent.Create(new { acknowledged_by = "desktop-op" }, options: JsonOptions)
        };
        ackReq.Headers.Add("X-Api-Key", TestApiKey);
        var ackRes = await client.SendAsync(ackReq);
        Assert.Equal(HttpStatusCode.OK, ackRes.StatusCode);
        var acked = await ackRes.Content.ReadFromJsonAsync<AlertEvent>(JsonOptions);
        Assert.NotNull(acked);
        Assert.Equal(AlertState.Acknowledged, acked.Status);

        using var resolveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/alerts/{activeAlert.Id}/resolve");
        resolveReq.Headers.Add("X-Api-Key", TestApiKey);
        var resolveRes = await client.SendAsync(resolveReq);
        Assert.Equal(HttpStatusCode.OK, resolveRes.StatusCode);
        var resolved = await resolveRes.Content.ReadFromJsonAsync<AlertEvent>(JsonOptions);
        Assert.NotNull(resolved);
        Assert.Equal(AlertState.Resolved, resolved.Status);

        // Delete rule
        using var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rules/{createdRule.Id}");
        delReq.Headers.Add("X-Api-Key", TestApiKey);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(delReq)).StatusCode);
    }

    [Fact]
    public async Task FailsClosed503_WhenApiKeyUnset()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"syspulse_failclosed_{Guid.NewGuid():N}.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["SYSPULSE_API_KEY"] = "",
                    ["SYSPULSE_DB_PATH"] = tempDb
                });
            });
        });

        try
        {
            using var client = factory.CreateClient();
            var sample = TestSamples.Create(DateTimeOffset.UtcNow);
            var res = await client.PostAsJsonAsync("/api/v1/ingest", sample, JsonOptions);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                if (File.Exists(tempDb + suffix))
                {
                    try { File.Delete(tempDb + suffix); } catch { /* cleanup */ }
                }
            }
        }
    }

    [Fact]
    public async Task RejectsUnsupportedSchemaVersion()
    {
        using var client = _factory.CreateClient();
        var bad = TestSamples.Create(DateTimeOffset.UtcNow) with { SchemaVersion = 99 };
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(bad, options: JsonOptions)
        };
        req.Headers.Add("X-Api-Key", TestApiKey);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task RejectsUnauthenticatedMalformedJsonBeforeModelBinding()
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/v1/ingest", content)).StatusCode);
    }

    [Fact]
    public async Task RejectsDuplicateApiKey_InvalidEnum_AndFutureTimestamp()
    {
        using var client = _factory.CreateClient();
        var sample = TestSamples.Create(DateTimeOffset.UtcNow);

        using var dupKeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(sample, options: JsonOptions)
        };
        dupKeyReq.Headers.TryAddWithoutValidation("X-Api-Key", [TestApiKey, TestApiKey]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(dupKeyReq)).StatusCode);

        using var futureReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(TestSamples.Create(DateTimeOffset.UtcNow.AddHours(2)), options: JsonOptions)
        };
        futureReq.Headers.Add("X-Api-Key", TestApiKey);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(futureReq)).StatusCode);

        using var badEnumReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rules")
        {
            Content = new StringContent(
                """{"name":"BadOp","metric":"cpu.total_percent","operator":999,"threshold":80,"severity":"Warning","for_seconds":0,"cooldown_seconds":0,"enabled":true}""",
                System.Text.Encoding.UTF8,
                "application/json")
        };
        badEnumReq.Headers.Add("X-Api-Key", TestApiKey);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(badEnumReq)).StatusCode);
    }

    [Fact]
    public void Broadcaster_EnforcesMaxSubscriberCapUnderConcurrency()
    {
        const int cap = 4;
        var broadcaster = new TelemetryBroadcaster(maxSubscribers: cap);
        var accepted = 0;

        Parallel.For(0, 32, _ =>
        {
            if (broadcaster.TrySubscribe() is not null)
            {
                Interlocked.Increment(ref accepted);
            }
        });

        Assert.Equal(cap, accepted);
    }

    public void Dispose()
    {
        _factory.Dispose();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* best-effort cleanup */ }
            }
        }
    }
}
