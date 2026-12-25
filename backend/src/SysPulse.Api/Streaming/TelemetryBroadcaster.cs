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
    /// <summary>Maximum concurrent SSE subscribers retained in memory.</summary>
    public const int DefaultMaxSubscribers = 128;

    private readonly int _maxSubscribers;
    private readonly ConcurrentDictionary<Guid, Subscription> _subscribers = new();
    private int _subscriberCount;

    private sealed class Subscription
    {
        public required Channel<SseMessage> Channel { get; init; }
        public string? HostId { get; init; }
    }

    /// <summary>
    /// Creates a broadcaster enforcing a maximum concurrent subscriber count.
    /// </summary>
    /// <param name="maxSubscribers">Upper bound on active SSE connections.</param>
    public TelemetryBroadcaster(int maxSubscribers = DefaultMaxSubscribers)
    {
        _maxSubscribers = Math.Max(1, maxSubscribers);
    }

    /// <summary>
    /// Registers a new SSE subscriber with a bounded drop-oldest buffer, or returns <c>null</c> at capacity.
    /// </summary>
    public (Guid Id, ChannelReader<SseMessage> Reader)? TrySubscribe(string? hostId = null)
    {
        while (true)
        {
            var current = Volatile.Read(ref _subscriberCount);
            if (current >= _maxSubscribers)
            {
                return null;
            }
            if (Interlocked.CompareExchange(ref _subscriberCount, current + 1, current) == current)
            {
                break;
            }
        }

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
    /// Registers a new SSE subscriber, throwing when the subscriber cap is reached.
    /// </summary>
    public (Guid Id, ChannelReader<SseMessage> Reader) Subscribe(string? hostId = null) =>
        TrySubscribe(hostId) ?? throw new InvalidOperationException("maximum SSE subscriber limit reached");

    /// <summary>
    /// Removes a subscriber and completes its channel.
    /// </summary>
    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var sub))
        {
            Interlocked.Decrement(ref _subscriberCount);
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
