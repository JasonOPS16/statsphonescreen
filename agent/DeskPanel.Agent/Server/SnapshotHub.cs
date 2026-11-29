using System.Threading.Channels;
using DeskPanel.Agent.Protocol;

namespace DeskPanel.Agent.Server;

/// <summary>
/// Holds the latest snapshot and fans it out to connected clients.
///
/// Each subscriber gets a one-slot channel that drops the oldest value when it is full, so a
/// phone that cannot keep up loses intermediate snapshots instead of making the agent buffer
/// them. Telemetry is only interesting while it is current: a slow client should see a recent
/// value, never a backlog of stale ones. The sampler therefore never blocks on a slow client.
/// </summary>
public sealed class SnapshotHub
{
    private readonly Lock _gate = new();
    private readonly List<Channel<Snap>> _subscribers = [];

    /// <summary>
    /// Completed once the sampler has described the machine.
    ///
    /// A client can connect before that happens: Kestrel accepts as soon as it is listening,
    /// while the first sensor refresh takes seconds on an elevated run that enumerates storage
    /// devices. Handing out a null hello in that window left the app connected but with
    /// nothing to show, waiting forever for a message that had already been skipped. Clients
    /// now await this instead.
    /// </summary>
    private readonly TaskCompletionSource<Hello> _helloReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Snap? _latest;

    /// <summary>The machine description, or null until the sampler has opened the sensors.</summary>
    public Hello? Hello
    {
        get => _helloReady.Task.IsCompletedSuccessfully ? _helloReady.Task.Result : null;
        set
        {
            if (value is not null)
            {
                _helloReady.TrySetResult(value);
            }
        }
    }

    /// <summary>Waits until the machine has been described. The sampler completes this once.</summary>
    public Task<Hello> HelloAsync(CancellationToken cancel) => _helloReady.Task.WaitAsync(cancel);

    /// <summary>
    /// The most recent snapshot, so a client that connects between ticks has something to draw
    /// immediately rather than waiting up to a second for the next one.
    /// </summary>
    public Snap? Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    public int SubscriberCount
    {
        get
        {
            lock (_gate)
            {
                return _subscribers.Count;
            }
        }
    }

    public void Publish(Snap snap)
    {
        lock (_gate)
        {
            _latest = snap;
            foreach (Channel<Snap> subscriber in _subscribers)
            {
                // Bounded with DropOldest, so this never blocks and never fails.
                subscriber.Writer.TryWrite(snap);
            }
        }
    }

    public Subscription Subscribe()
    {
        var channel = Channel.CreateBounded<Snap>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        lock (_gate)
        {
            _subscribers.Add(channel);
        }

        return new Subscription(this, channel);
    }

    private void Unsubscribe(Channel<Snap> channel)
    {
        lock (_gate)
        {
            _subscribers.Remove(channel);
        }

        channel.Writer.TryComplete();
    }

    public sealed class Subscription(SnapshotHub hub, Channel<Snap> channel) : IDisposable
    {
        public ChannelReader<Snap> Reader => channel.Reader;

        public void Dispose() => hub.Unsubscribe(channel);
    }
}
