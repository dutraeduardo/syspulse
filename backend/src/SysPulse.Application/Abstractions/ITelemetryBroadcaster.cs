namespace SysPulse.Application.Abstractions;

/// <summary>
/// Server-Sent Events message dispatched to connected desktop clients.
/// </summary>
/// <param name="EventType">SSE event name (<c>telemetry</c> or <c>alert</c>).</param>
/// <param name="HostId">Host identifier for optional client filtering.</param>
/// <param name="JsonData">Pre-serialized JSON payload.</param>
public sealed record SseMessage(string EventType, string HostId, string JsonData);

/// <summary>
/// Abstraction for publishing real-time telemetry and alert events to SSE subscribers.
/// </summary>
public interface ITelemetryBroadcaster
{
    /// <summary>
    /// Broadcasts an event to all matching subscribers without blocking ingestion.
    /// </summary>
    void Publish(SseMessage message);
}
