using DeskPanel.Agent.Protocol;
using DeskPanel.Agent.Server;

namespace DeskPanel.Agent.Tests;

public class SnapshotHubTests
{
    private static Snap SnapAt(long t) =>
        new(t,
            new CpuSnap(0, [], [], null, null, null),
            GpuSnap.Asleep(),
            new RamSnap(null),
            [],
            new NetSnap(null, null));

    [Fact]
    public void A_slow_client_loses_snapshots_rather_than_making_the_agent_buffer_them()
    {
        var hub = new SnapshotHub();
        using SnapshotHub.Subscription subscription = hub.Subscribe();

        // Three ticks arrive while the client reads nothing.
        hub.Publish(SnapAt(1));
        hub.Publish(SnapAt(2));
        hub.Publish(SnapAt(3));

        Assert.True(subscription.Reader.TryRead(out Snap? received));
        Assert.Equal(3, received!.T); // the newest, not a backlog starting at 1
        Assert.False(subscription.Reader.TryRead(out _));
    }

    [Fact]
    public void Publishing_never_blocks_when_nobody_is_reading()
    {
        var hub = new SnapshotHub();
        using SnapshotHub.Subscription _ = hub.Subscribe();

        for (int i = 0; i < 10_000; i++)
        {
            hub.Publish(SnapAt(i));
        }

        Assert.Equal(1, hub.SubscriberCount);
    }

    [Fact]
    public void Every_subscriber_sees_the_same_snapshot()
    {
        var hub = new SnapshotHub();
        using SnapshotHub.Subscription first = hub.Subscribe();
        using SnapshotHub.Subscription second = hub.Subscribe();

        hub.Publish(SnapAt(7));

        Assert.True(first.Reader.TryRead(out Snap? a));
        Assert.True(second.Reader.TryRead(out Snap? b));
        Assert.Equal(7, a!.T);
        Assert.Equal(7, b!.T);
    }

    [Fact]
    public void Latest_lets_a_client_draw_immediately_instead_of_waiting_for_the_next_tick()
    {
        var hub = new SnapshotHub();
        Assert.Null(hub.Latest);

        hub.Publish(SnapAt(42));

        Assert.Equal(42, hub.Latest!.T);
    }

    [Fact]
    public async Task A_client_connecting_before_the_first_sensor_read_still_gets_hello()
    {
        // Kestrel accepts as soon as it is listening, while the first sensor refresh takes
        // seconds on an elevated run. Skipping hello in that window left the app connected
        // with nothing to show, stuck on "Connecting" forever.
        var hub = new SnapshotHub();
        Assert.Null(hub.Hello);

        Task<Hello> waiting = hub.HelloAsync(CancellationToken.None);
        Assert.False(waiting.IsCompleted);

        hub.Hello = new Hello(
            "HOST", new CpuInfo(null, null, null), new GpuInfo(null, null), null, []);

        Hello hello = await waiting;
        Assert.Equal("HOST", hello.Host);
    }

    [Fact]
    public async Task Hello_is_available_immediately_once_it_has_been_set()
    {
        var hub = new SnapshotHub
        {
            Hello = new Hello("HOST", new CpuInfo(null, null, null), new GpuInfo(null, null), null, []),
        };

        Assert.NotNull(hub.Hello);
        Hello hello = await hub.HelloAsync(CancellationToken.None);
        Assert.Equal("HOST", hello.Host);
    }

    [Fact]
    public void Disposing_a_subscription_removes_it()
    {
        var hub = new SnapshotHub();
        SnapshotHub.Subscription subscription = hub.Subscribe();
        Assert.Equal(1, hub.SubscriberCount);

        subscription.Dispose();

        Assert.Equal(0, hub.SubscriberCount);
        hub.Publish(SnapAt(1)); // must not throw with a disposed subscriber registered
    }

    [Fact]
    public void Publishing_from_many_threads_is_safe()
    {
        var hub = new SnapshotHub();
        using SnapshotHub.Subscription _ = hub.Subscribe();

        Parallel.For(0, 1000, i =>
        {
            hub.Publish(SnapAt(i));
            using SnapshotHub.Subscription transient = hub.Subscribe();
            hub.Publish(SnapAt(i));
        });

        Assert.Equal(1, hub.SubscriberCount);
    }
}
