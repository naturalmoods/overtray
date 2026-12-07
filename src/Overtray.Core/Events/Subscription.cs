using System.Threading.Channels;

namespace Overtray.Core.Events;

public sealed class Subscription : IDisposable
{
    private const int LiveCapacity = 256;

    private readonly Channel<PanelEvent> _channel;
    private readonly EventQueue _queue;
    private int _disposed;

    internal Subscription(EventQueue queue, IReadOnlyList<PanelEvent> replay, bool needsReset)
    {
        _queue = queue;
        Replay = replay;
        NeedsReset = needsReset;
        _channel = Channel.CreateBounded<PanelEvent>(new BoundedChannelOptions(LiveCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
    }

    public IReadOnlyList<PanelEvent> Replay { get; }

    public bool NeedsReset { get; }

    public ChannelReader<PanelEvent> Events => _channel.Reader;

    internal ChannelWriter<PanelEvent> Writer => _channel.Writer;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _queue.Unsubscribe(this);
        _channel.Writer.TryComplete();
    }
}
