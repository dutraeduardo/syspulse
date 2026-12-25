using SysPulse.Domain.Models;

namespace SysPulse.Tests;

internal static class TestSamples
{
    public static TelemetrySample Create(
        DateTimeOffset timestampUtc,
        string hostId = "test-host",
        double cpuTotal = 25.0,
        double memUsedPct = 50.0,
        double tempCelsius = 52.0,
        double load1m = 1.2,
        double diskWriteBps = 1024 * 1024,
        double netRxBps = 512 * 1024,
        double? diskUsedPercent = 42.5)
    {
        return new TelemetrySample
        {
            SchemaVersion = 1,
            TimestampUtc = timestampUtc,
            Host = new HostMetadata
            {
                HostId = hostId,
                Hostname = hostId,
                KernelRelease = "7.3.9-300.fc45.x86_64",
                UptimeSeconds = 3600,
                CpuCount = 4
            },
            Cpu = new CpuMetrics
            {
                TotalPercent = cpuTotal,
                UserPercent = cpuTotal * 0.7,
                SystemPercent = cpuTotal * 0.25,
                IowaitPercent = cpuTotal * 0.05,
                IdlePercent = 100.0 - cpuTotal,
                Cores =
                [
                    new CpuCoreMetric { Core = 0, TotalPercent = cpuTotal, UserPercent = cpuTotal * 0.7, SystemPercent = cpuTotal * 0.3, IowaitPercent = 0, IdlePercent = 100 - cpuTotal },
                    new CpuCoreMetric { Core = 1, TotalPercent = cpuTotal, UserPercent = cpuTotal * 0.7, SystemPercent = cpuTotal * 0.3, IowaitPercent = 0, IdlePercent = 100 - cpuTotal }
                ]
            },
            Memory = new MemoryMetrics
            {
                TotalBytes = 16L * 1024 * 1024 * 1024,
                AvailableBytes = (long)(16L * 1024 * 1024 * 1024 * (1 - memUsedPct / 100.0)),
                UsedBytes = (long)(16L * 1024 * 1024 * 1024 * (memUsedPct / 100.0)),
                CachedBytes = 2L * 1024 * 1024 * 1024,
                BuffersBytes = 256L * 1024 * 1024,
                SwapTotalBytes = 4L * 1024 * 1024 * 1024,
                SwapUsedBytes = 128L * 1024 * 1024,
                UsedPercent = memUsedPct,
                SwapUsedPercent = 3.125
            },
            Load = new LoadMetrics
            {
                OneMin = load1m,
                FiveMin = load1m * 0.8,
                FifteenMin = load1m * 0.6,
                RunningProcesses = 2,
                TotalProcesses = 400
            },
            Disks =
            [
                new DiskMetric { Name = "nvme0n1", ReadBytesPerSec = 2048, WriteBytesPerSec = diskWriteBps }
            ],
            Networks =
            [
                new NetworkMetric { Interface = "enp5s0", RxBytesPerSec = netRxBps, TxBytesPerSec = 65536, RxErrors = 0, TxErrors = 0, RxDrops = 0, TxDrops = 0 }
            ],
            Thermals =
            [
                new ThermalMetric { Label = "k10temp/Tctl", TempCelsius = tempCelsius }
            ],
            DiskUsedPercent = diskUsedPercent
        };
    }
}
