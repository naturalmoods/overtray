namespace Overtray.Core.Notifications;

public sealed record SuppressedBurst(string App, int Count);

public sealed class BurstLimiter
{
    private readonly int _maxPerWindow;
    private readonly TimeSpan _window;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, WindowState> _windows = new(StringComparer.OrdinalIgnoreCase);

    public BurstLimiter(int maxPerWindow = 10, TimeSpan? window = null, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPerWindow, 1);
        if (window < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(window));

        _maxPerWindow = maxPerWindow;
        _window = window ?? TimeSpan.FromSeconds(10);
        _time = time ?? TimeProvider.System;
    }

    public bool TryAcquire(string app)
    {
        var now = _time.GetUtcNow();
        if (!_windows.TryGetValue(app, out var state) || now - state.Start >= _window)
        {
            // Suppressed count survives into the next window until DrainSuppressed reports it.
            _windows[app] = new WindowState(now, 1, state?.Suppressed ?? 0);
            return true;
        }

        if (state.Count < _maxPerWindow)
        {
            state.Count++;
            return true;
        }

        state.Suppressed++;
        return false;
    }

    // True while a summary is still owed by DrainSuppressed.
    public bool HasSuppressed => _windows.Values.Any(state => state.Suppressed > 0);

    public IReadOnlyList<SuppressedBurst> DrainSuppressed()
    {
        var now = _time.GetUtcNow();
        var drained = new List<SuppressedBurst>();

        foreach (var (app, state) in _windows)
        {
            if (now - state.Start >= _window && state.Suppressed > 0)
            {
                drained.Add(new SuppressedBurst(app, state.Suppressed));
                state.Suppressed = 0;
            }
        }

        return drained;
    }

    private sealed class WindowState(DateTimeOffset start, int count, int suppressed)
    {
        public DateTimeOffset Start { get; } = start;

        public int Count { get; set; } = count;

        public int Suppressed { get; set; } = suppressed;
    }
}
