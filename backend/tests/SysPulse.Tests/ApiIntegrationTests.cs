using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Models;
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
    public async Task RejectsUnauthorized_IngestsValid_TriggersAlerts_CrudRules_AndStreamsSse()
    {
        using var client = _factory.CreateClient();

        // Security headers on /health
        var healthRes = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthRes.StatusCode);
        Assert.Equal("nosniff", healthRes.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", healthRes.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", healthRes.Headers.GetValues("Referrer-Policy").Single());

        var sample = TestSamples.Create(DateTimeOffset.UtcNow, cpuTotal: 96.5);

        // Missing API key -> 401
        var unauthRes = await client.PostAsJsonAsync("/api/v1/ingest", sample, JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        // Wrong API key -> 401
        using var wrongReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(sample, options: JsonOptions)
        };
        wrongReq.Headers.Add("X-Api-Key", "wrong-key");
        var wrongRes = await client.SendAsync(wrongReq);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongRes.StatusCode);

        // Create immediate alert rule (for_seconds: 0) via authorized POST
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
        var connectLine = await sseReader.ReadLineAsync(sseCts.Token);
        Assert.Equal(": connected", connectLine);

        // Valid ingest -> 202 Accepted and emits alert
        using var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(sample, options: JsonOptions)
        };
        ingestReq.Headers.Add("X-Api-Key", TestApiKey);
        var ingestRes = await client.SendAsync(ingestReq);
        Assert.Equal(HttpStatusCode.Accepted, ingestRes.StatusCode);

        // Verify SSE delivers telemetry event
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

        // Latest sample matches
        var latest = await client.GetFromJsonAsync<TelemetrySample>("/api/v1/metrics/latest", JsonOptions);
        Assert.NotNull(latest);
        Assert.Equal(96.5, latest.Cpu.TotalPercent);

        // Active alert queryable
        var alerts = await client.GetFromJsonAsync<List<AlertEvent>>("/api/v1/alerts?status=active", JsonOptions);
        Assert.NotNull(alerts);
        Assert.Contains(alerts, a => a.RuleId == createdRule.Id && a.Status == AlertState.Firing);

        // Update rule
        using var putReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/rules/{createdRule.Id}")
        {
            Content = JsonContent.Create(new
            {
                name = "Immediate CPU Test Updated",
                metric = "cpu.total_percent",
                @operator = "Gt",
                threshold = 95.0,
                severity = "Warning",
                for_seconds = 0,
                cooldown_seconds = 0,
                enabled = false
            }, options: JsonOptions)
        };
        putReq.Headers.Add("X-Api-Key", TestApiKey);
        var putRes = await client.SendAsync(putReq);
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        // Delete rule
        using var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rules/{createdRule.Id}");
        delReq.Headers.Add("X-Api-Key", TestApiKey);
        var delRes = await client.SendAsync(delReq);
        Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);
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
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task RejectsUnauthenticatedMalformedJsonBeforeModelBinding()
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        var res = await client.PostAsync("/api/v1/ingest", content);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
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
        var dupRes = await client.SendAsync(dupKeyReq);
        Assert.Equal(HttpStatusCode.Unauthorized, dupRes.StatusCode);

        using var futureReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest")
        {
            Content = JsonContent.Create(
                TestSamples.Create(DateTimeOffset.UtcNow.AddHours(2)),
                options: JsonOptions)
        };
        futureReq.Headers.Add("X-Api-Key", TestApiKey);
        var futureRes = await client.SendAsync(futureReq);
        Assert.Equal(HttpStatusCode.BadRequest, futureRes.StatusCode);

        using var badEnumReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rules")
        {
            Content = new StringContent(
                """{"name":"BadOp","metric":"cpu.total_percent","operator":999,"threshold":80,"severity":"Warning","for_seconds":0,"cooldown_seconds":0,"enabled":true}""",
                System.Text.Encoding.UTF8,
                "application/json")
        };
        badEnumReq.Headers.Add("X-Api-Key", TestApiKey);
        var badEnumRes = await client.SendAsync(badEnumReq);
        Assert.Equal(HttpStatusCode.BadRequest, badEnumRes.StatusCode);
    }

    [Fact]
    public void Broadcaster_EnforcesMaxSubscriberCap()
    {
        var broadcaster = new SysPulse.Api.Streaming.TelemetryBroadcaster(maxSubscribers: 2);
        var s1 = broadcaster.TrySubscribe();
        var s2 = broadcaster.TrySubscribe();
        var s3 = broadcaster.TrySubscribe();
        Assert.NotNull(s1);
        Assert.NotNull(s2);
        Assert.Null(s3);
        broadcaster.Unsubscribe(s1.Value.Id);
        Assert.NotNull(broadcaster.TrySubscribe());
    }

    [Fact]
    public void Broadcaster_EnforcesMaxSubscriberCapUnderConcurrency()
    {
        const int cap = 4;
        var broadcaster = new SysPulse.Api.Streaming.TelemetryBroadcaster(maxSubscribers: cap);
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
