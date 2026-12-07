using Overtray.Core.Pairing;

namespace Overtray.App.Web;

// Tracks the live SSE streams so revoking the pairing (or shutting down) closes them at once.
internal sealed class SseConnections : IDisposable
{
    private readonly Lock _gate = new();
    private readonly HashSet<CancellationTokenSource> _live = [];
    private readonly SessionStore _sessions;
    private readonly Action _onRevoked;

    public SseConnections(SessionStore sessions)
    {
        _sessions = sessions;
        _onRevoked = CancelAll;
        sessions.Revoked += _onRevoked;
    }

    // Raised when a stream starts or ends, from the request thread.
    public event Action? Changed;

    public int LiveCount
    {
        get
        {
            lock (_gate)
                return _live.Count;
        }
    }

    public Registration Register(CancellationToken requestAborted)
    {
        var stream = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        lock (_gate)
            _live.Add(stream);

        Changed?.Invoke();
        return new Registration(this, stream);
    }

    public void CancelAll()
    {
        // Cancel under the lock: Unregister disposes the source, and this way the two can't race.
        lock (_gate)
        {
            foreach (CancellationTokenSource stream in _live)
                stream.Cancel();
        }
    }

    public void Dispose()
    {
        _sessions.Revoked -= _onRevoked;
        CancelAll();
    }

    private void Unregister(CancellationTokenSource stream)
    {
        lock (_gate)
        {
            if (!_live.Remove(stream))
                return;

            stream.Dispose();
        }

        Changed?.Invoke();
    }

    internal sealed class Registration(SseConnections owner, CancellationTokenSource stream) : IDisposable
    {
        // Cancelled on request abort, on session revoke and on shutdown.
        public CancellationToken Token => stream.Token;

        public void Dispose() => owner.Unregister(stream);
    }
}
