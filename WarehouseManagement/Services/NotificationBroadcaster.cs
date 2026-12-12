using System.Collections.Concurrent;
using System.Threading.Channels;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public interface INotificationBroadcaster
{
    long Version { get; }
    void NotifyChanged(string? reason = null);
    IDisposable Subscribe(out ChannelReader<NotificationChangeEvent> reader);
}

public sealed class NotificationBroadcaster : INotificationBroadcaster
{
    private readonly ConcurrentDictionary<Guid, Channel<NotificationChangeEvent>> _subscribers = new();
    private long _version;

    public long Version => Interlocked.Read(ref _version);

    public void NotifyChanged(string? reason = null)
    {
        var version = Interlocked.Increment(ref _version);
        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? "changed" : reason.Trim();
        var changeEvent = new NotificationChangeEvent(version, normalizedReason, AuditLogPolicy.NowGmt7());

        foreach (var subscriber in _subscribers.Values)
        {
            subscriber.Writer.TryWrite(changeEvent);
        }
    }

    public IDisposable Subscribe(out ChannelReader<NotificationChangeEvent> reader)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<NotificationChangeEvent>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        _subscribers[id] = channel;
        reader = channel.Reader;
        return new Subscription(_subscribers, id, channel);
    }

    private sealed class Subscription(
        ConcurrentDictionary<Guid, Channel<NotificationChangeEvent>> subscribers,
        Guid id,
        Channel<NotificationChangeEvent> channel) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            subscribers.TryRemove(id, out _);
            channel.Writer.TryComplete();
        }
    }
}
