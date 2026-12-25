using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using SysPulse.Domain.Alerts;
using SysPulse.Domain.Interfaces;
using SysPulse.Domain.Models;

namespace SysPulse.Infrastructure.Persistence;

/// <summary>
/// SQLite WAL-mode repository storing telemetry samples, hosts, alert rules, thresholds, and alert events.
/// All SQL commands use strictly bound parameters.
/// </summary>
public sealed class SqliteTelemetryRepository : ITelemetryRepository, IDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Creates a repository backed by the SQLite database file at <paramref name="databasePath"/>.
    /// </summary>
    /// <param name="databasePath">Filesystem path to the SQLite database.</param>
    public SqliteTelemetryRepository(string databasePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true
        };
        _connectionString = builder.ToString();
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);

            await using var pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode=WAL;";
            await pragma.ExecuteNonQueryAsync(cancellationToken);

            const string ddl = """
                CREATE TABLE IF NOT EXISTS telemetry_samples (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    host_id TEXT NOT NULL,
                    timestamp_utc TEXT NOT NULL,
                    payload_json TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_telemetry_host_ts
                    ON telemetry_samples (host_id, timestamp_utc DESC);
                CREATE INDEX IF NOT EXISTS idx_telemetry_ts
                    ON telemetry_samples (timestamp_utc DESC);

                CREATE TABLE IF NOT EXISTS alert_rules (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    metric TEXT NOT NULL,
                    operator TEXT NOT NULL,
                    threshold REAL NOT NULL,
                    severity TEXT NOT NULL,
                    for_seconds INTEGER NOT NULL,
                    cooldown_seconds INTEGER NOT NULL,
                    enabled INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS alert_events (
                    id TEXT PRIMARY KEY,
                    rule_id TEXT NOT NULL,
                    rule_name TEXT NOT NULL,
                    host_id TEXT NOT NULL,
                    metric TEXT NOT NULL,
                    severity TEXT NOT NULL,
                    status TEXT NOT NULL,
                    observed_value REAL NOT NULL,
                    threshold REAL NOT NULL,
                    timestamp_utc TEXT NOT NULL,
                    message TEXT NOT NULL,
                    acknowledged_at_utc TEXT NULL,
                    resolved_at_utc TEXT NULL,
                    acknowledged_by TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_alerts_ts
                    ON alert_events (timestamp_utc DESC);
                CREATE INDEX IF NOT EXISTS idx_alerts_rule_host_ts
                    ON alert_events (rule_id, host_id, timestamp_utc DESC);
                """;

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = ddl;
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            await EnsureAlertEventColumnsAsync(conn, cancellationToken);

            // Seed default rules if absent (ensures default-disk-high exists even on upgraded DBs).
            foreach (var rule in BuildDefaultRules())
            {
                await using var existsCmd = conn.CreateCommand();
                existsCmd.CommandText = "SELECT COUNT(1) FROM alert_rules WHERE id = $id;";
                existsCmd.Parameters.AddWithValue("$id", rule.Id);
                var exists = Convert.ToInt64(await existsCmd.ExecuteScalarAsync(cancellationToken)) > 0;
                if (!exists)
                {
                    await UpsertRuleInternalAsync(conn, rule, cancellationToken);
                }
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Returns the active SQLite journal mode (for diagnostics and verification tests).
    /// </summary>
    public async Task<string> GetJournalModeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return Convert.ToString(result) ?? "unknown";
    }

    /// <inheritdoc />
    public async Task SaveSampleAsync(TelemetrySample sample, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(sample, JsonOptions);
        var ts = sample.TimestampUtc.UtcDateTime.ToString("O");

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO telemetry_samples (host_id, timestamp_utc, payload_json)
                VALUES ($hostId, $ts, $payload);
                """;
            cmd.Parameters.AddWithValue("$hostId", sample.Host.HostId);
            cmd.Parameters.AddWithValue("$ts", ts);
            cmd.Parameters.AddWithValue("$payload", json);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<TelemetrySample?> GetLatestSampleAsync(string? hostId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();

        if (string.IsNullOrWhiteSpace(hostId))
        {
            cmd.CommandText = """
                SELECT payload_json
                FROM telemetry_samples
                ORDER BY timestamp_utc DESC, id DESC
                LIMIT 1;
                """;
        }
        else
        {
            cmd.CommandText = """
                SELECT payload_json
                FROM telemetry_samples
                WHERE host_id = $hostId
                ORDER BY timestamp_utc DESC, id DESC
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$hostId", hostId);
        }

        var raw = await cmd.ExecuteScalarAsync(cancellationToken) as string;
        return raw is null ? null : JsonSerializer.Deserialize<TelemetrySample>(raw, JsonOptions);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TelemetrySample>> GetHistoryAsync(
        DateTimeOffset sinceUtc,
        int maxPoints,
        string? hostId = null,
        CancellationToken cancellationToken = default)
    {
        var limitPoints = Math.Clamp(maxPoints, 1, 1000);
        var sinceIso = sinceUtc.UtcDateTime.ToString("O");

        await using var conn = await OpenConnectionAsync(cancellationToken);
        var ids = new List<long>();
        await using (var idCmd = conn.CreateCommand())
        {
            if (string.IsNullOrWhiteSpace(hostId))
            {
                idCmd.CommandText = """
                    SELECT id
                    FROM telemetry_samples
                    WHERE timestamp_utc >= $since
                    ORDER BY timestamp_utc ASC, id ASC;
                    """;
            }
            else
            {
                idCmd.CommandText = """
                    SELECT id
                    FROM telemetry_samples
                    WHERE host_id = $hostId AND timestamp_utc >= $since
                    ORDER BY timestamp_utc ASC, id ASC;
                    """;
                idCmd.Parameters.AddWithValue("$hostId", hostId);
            }
            idCmd.Parameters.AddWithValue("$since", sinceIso);

            await using var idReader = await idCmd.ExecuteReaderAsync(cancellationToken);
            while (await idReader.ReadAsync(cancellationToken))
            {
                ids.Add(idReader.GetInt64(0));
            }
        }

        if (ids.Count == 0)
        {
            return [];
        }

        var selectedIds = Downsample(ids, limitPoints);
        var results = new List<TelemetrySample>(selectedIds.Count);
        await using var cmd = conn.CreateCommand();
        var paramNames = new List<string>(selectedIds.Count);
        for (var i = 0; i < selectedIds.Count; i++)
        {
            var pname = $"$id{i}";
            paramNames.Add(pname);
            cmd.Parameters.AddWithValue(pname, selectedIds[i]);
        }
        cmd.CommandText = $"""
            SELECT payload_json
            FROM telemetry_samples
            WHERE id IN ({string.Join(", ", paramNames)})
            ORDER BY timestamp_utc ASC, id ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var payload = reader.GetString(0);
            var sample = JsonSerializer.Deserialize<TelemetrySample>(payload, JsonOptions);
            if (sample is not null)
            {
                results.Add(sample);
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<HostSummary>> GetHostsAsync(CancellationToken cancellationToken = default)
    {
        var hosts = new List<HostSummary>();
        var now = DateTimeOffset.UtcNow;

        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            WITH ranked AS (
                SELECT payload_json, timestamp_utc,
                       ROW_NUMBER() OVER (PARTITION BY host_id ORDER BY timestamp_utc DESC, id DESC) AS rn
                FROM telemetry_samples
            )
            SELECT payload_json
            FROM ranked
            WHERE rn = 1
            ORDER BY timestamp_utc DESC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var sample = JsonSerializer.Deserialize<TelemetrySample>(reader.GetString(0), JsonOptions);
            if (sample is null)
            {
                continue;
            }
            hosts.Add(new HostSummary
            {
                HostId = sample.Host.HostId,
                Hostname = sample.Host.Hostname,
                KernelRelease = sample.Host.KernelRelease,
                CpuCount = sample.Host.CpuCount,
                UptimeSeconds = sample.Host.UptimeSeconds,
                LastSeenUtc = sample.TimestampUtc,
                IsLive = (now - sample.TimestampUtc).TotalSeconds <= 5
            });
        }

        return hosts;
    }

    /// <inheritdoc />
    public async Task SaveAlertEventAsync(AlertEvent alertEvent, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO alert_events (
                    id, rule_id, rule_name, host_id, metric, severity, status,
                    observed_value, threshold, timestamp_utc, message,
                    acknowledged_at_utc, resolved_at_utc, acknowledged_by
                ) VALUES (
                    $id, $ruleId, $ruleName, $hostId, $metric, $severity, $status,
                    $observed, $threshold, $ts, $message,
                    $ackAt, $resolvedAt, $ackBy
                );
                """;
            cmd.Parameters.AddWithValue("$id", alertEvent.Id);
            cmd.Parameters.AddWithValue("$ruleId", alertEvent.RuleId);
            cmd.Parameters.AddWithValue("$ruleName", alertEvent.RuleName);
            cmd.Parameters.AddWithValue("$hostId", alertEvent.HostId);
            cmd.Parameters.AddWithValue("$metric", alertEvent.Metric);
            cmd.Parameters.AddWithValue("$severity", alertEvent.Severity.ToString());
            cmd.Parameters.AddWithValue("$status", alertEvent.Status.ToString());
            cmd.Parameters.AddWithValue("$observed", alertEvent.ObservedValue);
            cmd.Parameters.AddWithValue("$threshold", alertEvent.Threshold);
            cmd.Parameters.AddWithValue("$ts", alertEvent.TimestampUtc.UtcDateTime.ToString("O"));
            cmd.Parameters.AddWithValue("$message", alertEvent.Message);
            cmd.Parameters.AddWithValue("$ackAt", (object?)alertEvent.AcknowledgedAtUtc?.UtcDateTime.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$resolvedAt", (object?)alertEvent.ResolvedAtUtc?.UtcDateTime.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ackBy", (object?)alertEvent.AcknowledgedBy ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AlertEvent?> GetAlertByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                   observed_value, threshold, timestamp_utc, message,
                   acknowledged_at_utc, resolved_at_utc, acknowledged_by
            FROM alert_events
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadAlertEvent(reader) : null;
    }

    /// <inheritdoc />
    public async Task<AlertEvent?> UpdateAlertStatusAsync(
        string id,
        AlertState status,
        DateTimeOffset timestampUtc,
        string? acknowledgedBy = null,
        CancellationToken cancellationToken = default)
    {
        var iso = timestampUtc.UtcDateTime.ToString("O");
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            if (status == AlertState.Acknowledged)
            {
                cmd.CommandText = """
                    UPDATE alert_events
                    SET status = $status,
                        acknowledged_at_utc = COALESCE(acknowledged_at_utc, $ts),
                        acknowledged_by = COALESCE($ackBy, acknowledged_by)
                    WHERE id = $id;
                    """;
                cmd.Parameters.AddWithValue("$status", AlertState.Acknowledged.ToString());
                cmd.Parameters.AddWithValue("$ts", iso);
                cmd.Parameters.AddWithValue("$ackBy", (object?)acknowledgedBy ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$id", id);
            }
            else if (status == AlertState.Resolved)
            {
                cmd.CommandText = """
                    UPDATE alert_events
                    SET status = $status,
                        resolved_at_utc = COALESCE(resolved_at_utc, $ts),
                        acknowledged_by = COALESCE(acknowledged_by, $ackBy)
                    WHERE id = $id;
                    """;
                cmd.Parameters.AddWithValue("$status", AlertState.Resolved.ToString());
                cmd.Parameters.AddWithValue("$ts", iso);
                cmd.Parameters.AddWithValue("$ackBy", (object?)acknowledgedBy ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$id", id);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(status), status, "Only Acknowledged or Resolved transitions are supported.");
            }

            var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
            if (affected == 0)
            {
                return null;
            }

            await using var select = conn.CreateCommand();
            select.CommandText = """
                SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                       observed_value, threshold, timestamp_utc, message,
                       acknowledged_at_utc, resolved_at_utc, acknowledged_by
                FROM alert_events
                WHERE id = $id
                LIMIT 1;
                """;
            select.Parameters.AddWithValue("$id", id);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadAlertEvent(reader) : null;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AlertEvent>> GetAlertsAsync(
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var capped = Math.Clamp(limit, 1, 500);
        var normalized = statusFilter?.Trim().ToLowerInvariant() ?? "all";
        var list = new List<AlertEvent>();

        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = normalized switch
        {
            "active" => """
                WITH ranked AS (
                    SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                           observed_value, threshold, timestamp_utc, message,
                           acknowledged_at_utc, resolved_at_utc, acknowledged_by,
                           ROW_NUMBER() OVER (PARTITION BY rule_id, host_id ORDER BY timestamp_utc DESC, rowid DESC) AS rn
                    FROM alert_events
                )
                SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                       observed_value, threshold, timestamp_utc, message,
                       acknowledged_at_utc, resolved_at_utc, acknowledged_by
                FROM ranked
                WHERE rn = 1 AND status IN ('Active', 'Acknowledged', 'Firing')
                ORDER BY timestamp_utc DESC
                LIMIT $limit;
                """,
            "acknowledged" => """
                WITH ranked AS (
                    SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                           observed_value, threshold, timestamp_utc, message,
                           acknowledged_at_utc, resolved_at_utc, acknowledged_by,
                           ROW_NUMBER() OVER (PARTITION BY rule_id, host_id ORDER BY timestamp_utc DESC, rowid DESC) AS rn
                    FROM alert_events
                )
                SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                       observed_value, threshold, timestamp_utc, message,
                       acknowledged_at_utc, resolved_at_utc, acknowledged_by
                FROM ranked
                WHERE rn = 1 AND status = 'Acknowledged'
                ORDER BY timestamp_utc DESC
                LIMIT $limit;
                """,
            "resolved" => """
                SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                       observed_value, threshold, timestamp_utc, message,
                       acknowledged_at_utc, resolved_at_utc, acknowledged_by
                FROM alert_events
                WHERE status = 'Resolved'
                ORDER BY timestamp_utc DESC, rowid DESC
                LIMIT $limit;
                """,
            _ => """
                SELECT id, rule_id, rule_name, host_id, metric, severity, status,
                       observed_value, threshold, timestamp_utc, message,
                       acknowledged_at_utc, resolved_at_utc, acknowledged_by
                FROM alert_events
                ORDER BY timestamp_utc DESC, rowid DESC
                LIMIT $limit;
                """
        };
        cmd.Parameters.AddWithValue("$limit", capped);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadAlertEvent(reader));
        }

        return list;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AlertRule>> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        var rules = new List<AlertRule>();
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, metric, operator, threshold, severity, for_seconds, cooldown_seconds, enabled
            FROM alert_rules
            ORDER BY name ASC, id ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rules.Add(ReadRule(reader));
        }
        return rules;
    }

    /// <inheritdoc />
    public async Task<AlertRule?> GetRuleByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, metric, operator, threshold, severity, for_seconds, cooldown_seconds, enabled
            FROM alert_rules
            WHERE id = $id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadRule(reader) : null;
    }

    /// <inheritdoc />
    public async Task UpsertRuleAsync(AlertRule rule, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await UpsertRuleInternalAsync(conn, rule, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteRuleAsync(string id, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM alert_rules WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
            return affected > 0;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AlertThresholds> GetThresholdsAsync(CancellationToken cancellationToken = default)
    {
        var rules = await GetRulesAsync(cancellationToken);
        double Lookup(string id, double fallback) =>
            rules.FirstOrDefault(r => r.Id == id)?.Threshold ?? fallback;

        return new AlertThresholds
        {
            CpuPercent = Lookup(AlertMetrics.DefaultCpuRuleId, 85.0),
            MemoryPercent = Lookup(AlertMetrics.DefaultMemoryRuleId, 85.0),
            TempCelsius = Lookup(AlertMetrics.DefaultTempRuleId, 85.0),
            DiskPercent = Lookup(AlertMetrics.DefaultDiskRuleId, 90.0)
        };
    }

    /// <inheritdoc />
    public async Task SaveThresholdsAsync(AlertThresholds thresholds, CancellationToken cancellationToken = default)
    {
        var defaults = BuildDefaultRules();
        var updates = new (string Id, double Value)[]
        {
            (AlertMetrics.DefaultCpuRuleId, thresholds.CpuPercent),
            (AlertMetrics.DefaultMemoryRuleId, thresholds.MemoryPercent),
            (AlertMetrics.DefaultTempRuleId, thresholds.TempCelsius),
            (AlertMetrics.DefaultDiskRuleId, thresholds.DiskPercent)
        };

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var tx = conn.BeginTransaction();
            foreach (var (id, value) in updates)
            {
                await using var updateCmd = conn.CreateCommand();
                updateCmd.Transaction = tx;
                updateCmd.CommandText = "UPDATE alert_rules SET threshold = $threshold, enabled = 1 WHERE id = $id;";
                updateCmd.Parameters.AddWithValue("$threshold", value);
                updateCmd.Parameters.AddWithValue("$id", id);
                var affected = await updateCmd.ExecuteNonQueryAsync(cancellationToken);
                if (affected == 0)
                {
                    var template = defaults.First(r => r.Id == id) with { Threshold = value, Enabled = true };
                    await UpsertRuleInternalAsync(conn, template, cancellationToken, tx);
                }
            }
            await tx.CommitAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeSamplesOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM telemetry_samples WHERE timestamp_utc < $cutoff;";
            cmd.Parameters.AddWithValue("$cutoff", cutoffUtc.UtcDateTime.ToString("O"));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeResolvedAlertsOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                WITH latest AS (
                    SELECT id, status
                    FROM (
                        SELECT id, status,
                               ROW_NUMBER() OVER (PARTITION BY rule_id, host_id ORDER BY timestamp_utc DESC, rowid DESC) AS rn
                        FROM alert_events
                    )
                    WHERE rn = 1
                )
                DELETE FROM alert_events
                WHERE timestamp_utc < $cutoff
                  AND NOT EXISTS (
                      SELECT 1 FROM latest
                      WHERE latest.id = alert_events.id
                        AND latest.status IN ('Active', 'Acknowledged', 'Firing')
                  );
                """;
            cmd.Parameters.AddWithValue("$cutoff", cutoffUtc.UtcDateTime.ToString("O"));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Releases the internal write serialization semaphore.</summary>
    public void Dispose() => _writeLock.Dispose();

    /// <inheritdoc />
    public async Task<RepositoryHealth> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        var activeSince = DateTimeOffset.UtcNow.AddMinutes(-5).UtcDateTime.ToString("O");

        await using var activeCmd = conn.CreateCommand();
        activeCmd.CommandText = """
            SELECT COUNT(DISTINCT host_id)
            FROM telemetry_samples
            WHERE timestamp_utc >= $activeSince;
            """;
        activeCmd.Parameters.AddWithValue("$activeSince", activeSince);
        var activeHosts = Convert.ToInt32(await activeCmd.ExecuteScalarAsync(cancellationToken));

        await using var lastCmd = conn.CreateCommand();
        lastCmd.CommandText = "SELECT MAX(timestamp_utc) FROM telemetry_samples;";
        var lastRaw = await lastCmd.ExecuteScalarAsync(cancellationToken) as string;
        DateTimeOffset? lastTs = ParseTimestamp(lastRaw);

        return new RepositoryHealth
        {
            Database = "ok",
            ActiveHosts = activeHosts,
            LastSampleUtc = lastTs
        };
    }

    /// <summary>
    /// Deterministically reduces a sorted sequence to at most <paramref name="maxPoints"/>
    /// while preserving both the earliest and latest entries.
    /// </summary>
    public static IReadOnlyList<T> Downsample<T>(IReadOnlyList<T> items, int maxPoints)
    {
        if (items.Count <= maxPoints || maxPoints <= 1)
        {
            return maxPoints == 1 && items.Count > 1 ? [items[^1]] : items;
        }

        var result = new List<T>(maxPoints);
        var step = (double)(items.Count - 1) / (maxPoints - 1);
        for (var i = 0; i < maxPoints; i++)
        {
            var idx = (int)Math.Round(i * step);
            idx = Math.Clamp(idx, 0, items.Count - 1);
            result.Add(items[idx]);
        }
        return result;
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000;";
        await pragma.ExecuteNonQueryAsync(cancellationToken);

        return conn;
    }

    private static async Task EnsureAlertEventColumnsAsync(SqliteConnection conn, CancellationToken cancellationToken)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = conn.CreateCommand())
        {
            infoCmd.CommandText = "PRAGMA table_info(alert_events);";
            await using var reader = await infoCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existing.Add(reader.GetString(1));
            }
        }

        var migrations = new[]
        {
            ("acknowledged_at_utc", "ALTER TABLE alert_events ADD COLUMN acknowledged_at_utc TEXT NULL;"),
            ("resolved_at_utc", "ALTER TABLE alert_events ADD COLUMN resolved_at_utc TEXT NULL;"),
            ("acknowledged_by", "ALTER TABLE alert_events ADD COLUMN acknowledged_by TEXT NULL;")
        };

        foreach (var (col, sql) in migrations)
        {
            if (!existing.Contains(col))
            {
                await using var alter = conn.CreateCommand();
                alter.CommandText = sql;
                await alter.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    private static async Task UpsertRuleInternalAsync(
        SqliteConnection conn,
        AlertRule rule,
        CancellationToken cancellationToken,
        SqliteTransaction? transaction = null)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO alert_rules (
                id, name, metric, operator, threshold, severity, for_seconds, cooldown_seconds, enabled
            ) VALUES (
                $id, $name, $metric, $op, $threshold, $severity, $forSec, $cooldownSec, $enabled
            )
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                metric = excluded.metric,
                operator = excluded.operator,
                threshold = excluded.threshold,
                severity = excluded.severity,
                for_seconds = excluded.for_seconds,
                cooldown_seconds = excluded.cooldown_seconds,
                enabled = excluded.enabled;
            """;
        cmd.Parameters.AddWithValue("$id", rule.Id);
        cmd.Parameters.AddWithValue("$name", rule.Name);
        cmd.Parameters.AddWithValue("$metric", rule.Metric);
        cmd.Parameters.AddWithValue("$op", rule.Operator.ToString());
        cmd.Parameters.AddWithValue("$threshold", rule.Threshold);
        cmd.Parameters.AddWithValue("$severity", rule.Severity.ToString());
        cmd.Parameters.AddWithValue("$forSec", rule.ForSeconds);
        cmd.Parameters.AddWithValue("$cooldownSec", rule.CooldownSeconds);
        cmd.Parameters.AddWithValue("$enabled", rule.Enabled ? 1 : 0);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static AlertEvent ReadAlertEvent(SqliteDataReader reader)
    {
        var statusRaw = reader.GetString(6);
        var status = string.Equals(statusRaw, "Firing", StringComparison.OrdinalIgnoreCase)
            ? AlertState.Active
            : Enum.Parse<AlertState>(statusRaw, ignoreCase: true);

        return new AlertEvent
        {
            Id = reader.GetString(0),
            RuleId = reader.GetString(1),
            RuleName = reader.GetString(2),
            HostId = reader.GetString(3),
            Metric = reader.GetString(4),
            Severity = Enum.Parse<AlertSeverity>(reader.GetString(5), ignoreCase: true),
            Status = status,
            ObservedValue = reader.GetDouble(7),
            Threshold = reader.GetDouble(8),
            TimestampUtc = ParseTimestamp(reader.GetString(9)) ?? DateTimeOffset.UtcNow,
            Message = reader.GetString(10),
            AcknowledgedAtUtc = reader.IsDBNull(11) ? null : ParseTimestamp(reader.GetString(11)),
            ResolvedAtUtc = reader.IsDBNull(12) ? null : ParseTimestamp(reader.GetString(12)),
            AcknowledgedBy = reader.IsDBNull(13) ? null : reader.GetString(13)
        };
    }

    private static AlertRule ReadRule(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        Metric = reader.GetString(2),
        Operator = Enum.Parse<AlertOperator>(reader.GetString(3), ignoreCase: true),
        Threshold = reader.GetDouble(4),
        Severity = Enum.Parse<AlertSeverity>(reader.GetString(5), ignoreCase: true),
        ForSeconds = reader.GetInt32(6),
        CooldownSeconds = reader.GetInt32(7),
        Enabled = reader.GetInt32(8) != 0
    };

    private static DateTimeOffset? ParseTimestamp(string? raw) =>
        !string.IsNullOrEmpty(raw) && DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;

    private static IReadOnlyList<AlertRule> BuildDefaultRules() =>
    [
        new AlertRule
        {
            Id = AlertMetrics.DefaultCpuRuleId,
            Name = "High CPU Utilization",
            Metric = "cpu.total_percent",
            Operator = AlertOperator.Gt,
            Threshold = 85.0,
            Severity = AlertSeverity.Warning,
            ForSeconds = 15,
            CooldownSeconds = 60,
            Enabled = true
        },
        new AlertRule
        {
            Id = AlertMetrics.DefaultMemoryRuleId,
            Name = "High Memory Pressure",
            Metric = "memory.used_percent",
            Operator = AlertOperator.Gt,
            Threshold = 85.0,
            Severity = AlertSeverity.Warning,
            ForSeconds = 15,
            CooldownSeconds = 60,
            Enabled = true
        },
        new AlertRule
        {
            Id = AlertMetrics.DefaultTempRuleId,
            Name = "Elevated Sensor Temperature",
            Metric = "thermal.max_celsius",
            Operator = AlertOperator.Gt,
            Threshold = 85.0,
            Severity = AlertSeverity.Critical,
            ForSeconds = 10,
            CooldownSeconds = 60,
            Enabled = true
        },
        new AlertRule
        {
            Id = AlertMetrics.DefaultDiskRuleId,
            Name = "High Disk Utilization",
            Metric = "disk.used_percent",
            Operator = AlertOperator.Gt,
            Threshold = 90.0,
            Severity = AlertSeverity.Warning,
            ForSeconds = 30,
            CooldownSeconds = 120,
            Enabled = true
        },
        new AlertRule
        {
            Id = "default-load-high",
            Name = "High 1m Load Average",
            Metric = "load.one_min",
            Operator = AlertOperator.Gt,
            Threshold = Math.Round(Environment.ProcessorCount * 1.5, 1),
            Severity = AlertSeverity.Warning,
            ForSeconds = 30,
            CooldownSeconds = 90,
            Enabled = true
        }
    ];
}
