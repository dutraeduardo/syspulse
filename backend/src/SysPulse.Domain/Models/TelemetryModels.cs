namespace SysPulse.Domain.Models;

/// <summary>
/// Complete host telemetry snapshot matching wire contract <c>schema_version = 1</c>.
/// </summary>
public sealed record TelemetrySample
{
    /// <summary>Wire contract version (must be <c>1</c>).</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>UTC capture timestamp emitted by the agent.</summary>
    public required DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Host identity and kernel runtime metadata.</summary>
    public required HostMetadata Host { get; init; }

    /// <summary>Aggregate and per-core CPU utilization metrics.</summary>
    public required CpuMetrics Cpu { get; init; }

    /// <summary>RAM and swap utilization metrics.</summary>
    public required MemoryMetrics Memory { get; init; }

    /// <summary>Kernel load averages and task counts.</summary>
    public required LoadMetrics Load { get; init; }

    /// <summary>Physical disk throughput metrics.</summary>
    public required IReadOnlyList<DiskMetric> Disks { get; init; }

    /// <summary>Non-loopback network interface throughput and error counters.</summary>
    public required IReadOnlyList<NetworkMetric> Networks { get; init; }

    /// <summary>Available thermal sensor readings in degrees Celsius.</summary>
    public required IReadOnlyList<ThermalMetric> Thermals { get; init; }

    /// <summary>Optional root filesystem utilization percentage (0..100).</summary>
    public double? DiskUsedPercent { get; init; }
}

/// <summary>
/// Summary of a host known to the telemetry store.
/// </summary>
public sealed record HostSummary
{
    /// <summary>Stable host identifier.</summary>
    public required string HostId { get; init; }

    /// <summary>Reported OS hostname.</summary>
    public required string Hostname { get; init; }

    /// <summary>Linux kernel release string.</summary>
    public required string KernelRelease { get; init; }

    /// <summary>Logical CPU core count.</summary>
    public required int CpuCount { get; init; }

    /// <summary>Last observed uptime in seconds.</summary>
    public required double UptimeSeconds { get; init; }

    /// <summary>UTC timestamp of the most recent telemetry sample for this host.</summary>
    public required DateTimeOffset LastSeenUtc { get; init; }

    /// <summary>Whether the host reported within the last 5 seconds.</summary>
    public required bool IsLive { get; init; }
}

/// <summary>
/// Host identity and kernel runtime metadata.
/// </summary>
public sealed record HostMetadata
{
    /// <summary>Stable host identifier.</summary>
    public required string HostId { get; init; }

    /// <summary>Reported OS hostname.</summary>
    public required string Hostname { get; init; }

    /// <summary>Linux kernel release string.</summary>
    public required string KernelRelease { get; init; }

    /// <summary>Host uptime in seconds.</summary>
    public required double UptimeSeconds { get; init; }

    /// <summary>Number of logical CPU cores.</summary>
    public required int CpuCount { get; init; }
}

/// <summary>
/// Aggregate and per-logical-core CPU utilization percentages.
/// </summary>
public sealed record CpuMetrics
{
    /// <summary>Aggregate busy percentage (0..100).</summary>
    public required double TotalPercent { get; init; }

    /// <summary>Aggregate user-space percentage.</summary>
    public required double UserPercent { get; init; }

    /// <summary>Aggregate kernel-space percentage.</summary>
    public required double SystemPercent { get; init; }

    /// <summary>Aggregate I/O wait percentage.</summary>
    public required double IowaitPercent { get; init; }

    /// <summary>Aggregate idle percentage.</summary>
    public required double IdlePercent { get; init; }

    /// <summary>Per-logical-core utilization percentages.</summary>
    public required IReadOnlyList<CpuCoreMetric> Cores { get; init; }
}

/// <summary>
/// Utilization percentages for one logical CPU core.
/// </summary>
public sealed record CpuCoreMetric
{
    /// <summary>Zero-based logical core index.</summary>
    public required int Core { get; init; }

    /// <summary>Total busy percentage for this core.</summary>
    public required double TotalPercent { get; init; }

    /// <summary>User-space percentage for this core.</summary>
    public required double UserPercent { get; init; }

    /// <summary>Kernel-space percentage for this core.</summary>
    public required double SystemPercent { get; init; }

    /// <summary>I/O wait percentage for this core.</summary>
    public required double IowaitPercent { get; init; }

    /// <summary>Idle percentage for this core.</summary>
    public required double IdlePercent { get; init; }
}

/// <summary>
/// RAM and swap byte counts and utilization percentages.
/// </summary>
public sealed record MemoryMetrics
{
    /// <summary>Total installed RAM in bytes.</summary>
    public required long TotalBytes { get; init; }

    /// <summary>Available RAM in bytes.</summary>
    public required long AvailableBytes { get; init; }

    /// <summary>Used RAM in bytes.</summary>
    public required long UsedBytes { get; init; }

    /// <summary>Page cache bytes.</summary>
    public required long CachedBytes { get; init; }

    /// <summary>Buffer cache bytes.</summary>
    public required long BuffersBytes { get; init; }

    /// <summary>Total swap bytes.</summary>
    public required long SwapTotalBytes { get; init; }

    /// <summary>Used swap bytes.</summary>
    public required long SwapUsedBytes { get; init; }

    /// <summary>Used RAM percentage (0..100).</summary>
    public required double UsedPercent { get; init; }

    /// <summary>Used swap percentage (0..100).</summary>
    public required double SwapUsedPercent { get; init; }
}

/// <summary>
/// System load averages and process counts.
/// </summary>
public sealed record LoadMetrics
{
    /// <summary>1-minute load average.</summary>
    public required double OneMin { get; init; }

    /// <summary>5-minute load average.</summary>
    public required double FiveMin { get; init; }

    /// <summary>15-minute load average.</summary>
    public required double FifteenMin { get; init; }

    /// <summary>Runnable process count.</summary>
    public required long RunningProcesses { get; init; }

    /// <summary>Total scheduled tasks known to the kernel.</summary>
    public required long TotalProcesses { get; init; }
}

/// <summary>
/// Throughput rates for a physical block device.
/// </summary>
public sealed record DiskMetric
{
    /// <summary>Block device name (for example <c>nvme0n1</c>).</summary>
    public required string Name { get; init; }

    /// <summary>Read throughput in bytes per second.</summary>
    public required double ReadBytesPerSec { get; init; }

    /// <summary>Write throughput in bytes per second.</summary>
    public required double WriteBytesPerSec { get; init; }
}

/// <summary>
/// Throughput and cumulative error counters for a network interface.
/// </summary>
public sealed record NetworkMetric
{
    /// <summary>Interface name (for example <c>enp5s0</c>).</summary>
    public required string Interface { get; init; }

    /// <summary>Receive throughput in bytes per second.</summary>
    public required double RxBytesPerSec { get; init; }

    /// <summary>Transmit throughput in bytes per second.</summary>
    public required double TxBytesPerSec { get; init; }

    /// <summary>Cumulative receive error count.</summary>
    public required long RxErrors { get; init; }

    /// <summary>Cumulative transmit error count.</summary>
    public required long TxErrors { get; init; }

    /// <summary>Cumulative dropped receive packets.</summary>
    public required long RxDrops { get; init; }

    /// <summary>Cumulative dropped transmit packets.</summary>
    public required long TxDrops { get; init; }
}

/// <summary>
/// Temperature sensor reading in degrees Celsius.
/// </summary>
public sealed record ThermalMetric
{
    /// <summary>Sensor label (for example <c>k10temp/Tctl</c>).</summary>
    public required string Label { get; init; }

    /// <summary>Observed temperature in degrees Celsius.</summary>
    public required double TempCelsius { get; init; }
}
