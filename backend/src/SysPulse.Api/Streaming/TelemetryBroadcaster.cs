using System.Collections.Concurrent;
using System.Threading.Channels;

namespace SysPulse.Api.Streaming;

/// <summary>
/// Server-Sent Events message dispatched to connected dashboard clients.
/// </summary>
/// <param name="EventType">SSE event name (<c>telemetry</c> or <c>alert</c>).</param>
/// <param name="HostId">Host identifier for optional client filtering.</param>
/// <param name="JsonData">Pre-serialized JSON payload.</param>
public sealed record SseMessage(string EventType, string HostId, string JsonData);

/// <summary>
/// Thread-safe fan-out broadcaster managing bounded subscriber channels for SSE streams.
/// </summary>
public sealed class TelemetryBroadcaster
{
    private sealed class Subscription
    {
        public required Channel<SseMessage> Channel { get; init; }
        public string? HostId { get; init; }
    }

    private readonly ConcurrentDictionary<Guid, Subscription> _subscribers = new();

    /// <summary>
    /// Registers a new SSE subscriber with a bounded drop-oldest buffer.
    /// </summary>
    public (Guid Id, ChannelReader<SseMessage> Reader) Subscribe(string? hostId = null)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<SseMessage>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _subscribers[id] = new Subscription { Channel = channel, HostId = hostId };
        return (id, channel.Reader);
    }

    /// <summary>
    /// Removes a subscriber and completes its channel.
    /// </summary>
    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var sub))
        {
            sub.Channel.Writer.TryComplete();
        }
    }

    /// <summary>
    /// Broadcasts an event to all matching subscribers without blocking ingestion.
    /// </summary>
    public void Publish(SseMessage message)
    {
        foreach (var (_, sub) in _subscribers)
        {
            if (!string.IsNullOrWhiteSpace(sub.HostId)
                && !string.Equals(sub.HostId, message.HostId, StringComparison.Ordinal))
            {
                continue;
            }
            sub.Channel.Writer.TryWrite(message);
        }
    }
}
