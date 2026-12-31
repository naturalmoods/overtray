# Overtray.Core public API (contract)

Binding contract between `Overtray.Core` and `Overtray.App`. Implementers may add private/internal members, but must not change these public signatures.

All types live in `src/Overtray.Core`, target `net10.0`, nullable enabled, warnings are errors.
Every time-dependent class takes an optional `TimeProvider` (default `TimeProvider.System`) so tests can use `FakeTimeProvider`.

## Overtray.Core (Json/OvertrayJson.cs)

```csharp
namespace Overtray.Core;
public static class OvertrayJson
{
    // camelCase property names, no indentation, enums as camelCase strings, nulls written.
    public static JsonSerializerOptions Options { get; }
}
```

## Overtray.Core.Audio (Audio/AudioState.cs)

```csharp
public sealed record AudioDevice(string Id, string Name);
// Available=false: audio switching unavailable (e.g. IPolicyConfig broke); DefaultId null, Devices empty.
// Volume (0..1) and Muted belong to the default device.
public sealed record AudioState(bool Available, string? DefaultId, IReadOnlyList<AudioDevice> Devices, float Volume = 0, bool Muted = false)
{
    public static AudioState Unavailable { get; }
}
```

## Overtray.Core.Notifications

```csharp
// Notifications/NotificationItem.cs
// Id = Windows UserNotification.Id. Lines in original order.
// IconId: key of the app's logo (served by the App at /api/icons/{IconId}), null when there is none.
// Dismissed: no longer in the Windows notification center.
public sealed record NotificationItem(long Id, string App, DateTimeOffset Time, IReadOnlyList<string> Lines,
    string? IconId = null, bool Dismissed = false);

// Notifications/NotificationDedup.cs
public enum DedupResult { New, Updated, Duplicate }
public sealed class NotificationDedup
{
    // Baseline: notifications present at startup. Never reported as New/Updated afterwards,
    // unless their content changes (then Updated).
    public void AddBaseline(NotificationItem item);
    // New: unseen id. Updated: seen id, different content hash (app + lines). Duplicate: otherwise.
    // Also Duplicate: a *different* id whose content hash equals an item seen in the last 10 seconds
    // (apps that remove and re-add the same toast).
    public DedupResult Observe(NotificationItem item);
    // Forget ids that are no longer in the notification center (bounds memory) and return them,
    // except an id whose content hash is still present under another id (remove-and-re-add).
    public IReadOnlyList<long> RetainOnly(IReadOnlyCollection<long> presentIds);
}

// Notifications/BurstLimiter.cs
public sealed class BurstLimiter
{
    public BurstLimiter(int maxPerWindow = 10, TimeSpan? window = null /* default 10 s */, TimeProvider? time = null);
    // Fixed window per app (case-insensitive app name). true = forward, false = suppressed (counted).
    public bool TryAcquire(string app);
    // True while a suppressed count still waits for DrainSuppressed.
    public bool HasSuppressed { get; }
    // Apps whose window has ended with suppressed > 0; each returned once, then reset.
    public IReadOnlyList<SuppressedBurst> DrainSuppressed();
}
public sealed record SuppressedBurst(string App, int Count);
```

## Overtray.Core.Stats (Stats/GpuLoad.cs)

```csharp
public static class GpuLoad
{
    // "GPU Engine(*)\Utilization Percentage" instances ("pid_…_luid_…_phys_0_eng_0_engtype_3D", percent):
    // summed per GPU and engine type, the busiest sum as 0..1. null when no instance name could be read.
    public static double? FromEngines(IEnumerable<KeyValuePair<string, double>> engines);
}
```

## Overtray.Core.Media (Media/TrackProgress.cs)

```csharp
public sealed record TrackProgress(double Position, double Duration)   // seconds
{
    // The reported position plus, while playing, the time since the report (times rate), within the track.
    // null without a length, or when the report is older than the whole track.
    public static TrackProgress? At(
        DateTimeOffset now, TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset reportedAt, bool playing, double rate);
}
```

## Overtray.Core.Updates (Updates/ReleaseTag.cs)

```csharp
public static class ReleaseTag
{
    public static Version? Parse(string? tag);                 // "v1.2.3" → 1.2.3; null otherwise (pre-releases too)
    public static bool IsNewer(string? tag, Version current);  // compares three parts of current
}
```

## Overtray.Core.Events

```csharp
// Events/PanelEvent.cs
public static class PanelEventTypes
{
    public const string Notification = "notification";
    public const string NotificationUpdate = "notification-update";
    public const string NotificationDismissed = "notification-dismissed";
    public const string Audio = "audio";
    public const string Reset = "reset";
}
// Seq: monotonic, starts at 1 for each process. Data: JSON payload (OvertrayJson.Options).
public sealed record PanelEvent(long Seq, string Type, string Data, DateTimeOffset At);

public sealed record StateSnapshot(string InstanceId, long Seq,
    IReadOnlyList<NotificationItem> Notifications /* newest first, max 5 */, AudioState Audio);

// Events/EventQueue.cs
public sealed class EventQueue
{
    public EventQueue(TimeProvider? time = null, int capacity = 200, TimeSpan? replayWindow = null /* 60 s */, int historySize = 30);
    public string InstanceId { get; }            // 16 random bytes, lowercase hex, fixed per instance
    public long Seq { get; }                     // last assigned seq, 0 if none
    public PanelEvent PublishNotification(NotificationItem item);        // also pushes to history (newest first, max historySize)
    public PanelEvent PublishNotificationUpdate(NotificationItem item);  // replaces the item with the same Id in history if present
    // Marks the history item Dismissed; data {"id":n}. null (no event) when the id is not in history or already dismissed.
    public PanelEvent? PublishNotificationDismissed(long id);
    public PanelEvent PublishAudio(AudioState state);                    // also stores the current audio state
    public StateSnapshot GetState();                                     // Audio defaults to AudioState.Unavailable
    // Atomic replay + live subscription (no gap, no duplicate between them).
    public Subscription Subscribe(long? lastEventId);
    // Thread-safe: Publish*, GetState, Subscribe may be called from any thread concurrently.
}

// Events/Subscription.cs
public sealed class Subscription : IDisposable
{
    // lastEventId null: Replay empty, NeedsReset false.
    // lastEventId given: Replay = buffered events with Seq > lastEventId and At within replayWindow, ascending.
    // NeedsReset = true when those events cannot be fully replayed: lastEventId > Seq (other instance),
    //   or any event with Seq in (lastEventId, Seq] was evicted (capacity) or is older than replayWindow.
    //   When NeedsReset is true, Replay is empty.
    public IReadOnlyList<PanelEvent> Replay { get; }
    public bool NeedsReset { get; }
    // Live events published after the subscription was created. Bounded (256, drop oldest).
    // Completed when the subscription is disposed.
    public ChannelReader<PanelEvent> Events { get; }
    public void Dispose();   // unregisters, completes Events; idempotent
}
```

SSE `reset` events are produced by the web layer (`event: reset`, `data: {"instanceId":"..."}`, no `id:` line), not stored in the queue.

## Overtray.Core.Pairing

```csharp
// Pairing/PairingCodes.cs
public sealed class PairingCodes
{
    public PairingCodes(TimeProvider? time = null, TimeSpan? lifetime = null /* 2 min */, int maxFailedAttempts = 5);
    // 6 random bytes (RandomNumberGenerator), base64url without padding (8 chars).
    // Creating a new code invalidates the previous one.
    public string Create();
    // true once for the current, unexpired code (constant-time compare). Any successful
    // consume invalidates it. After maxFailedAttempts wrong codes, the current code is invalidated.
    public bool TryConsume(string? code);
    // Raised outside the lock after a successful TryConsume (e.g. to close the QR window).
    public event Action? Consumed;
}

// Pairing/ISessionStorage.cs
public interface ISessionStorage
{
    IReadOnlyList<string> Load();                 // stored hashes; empty if none
    void Save(IReadOnlyList<string> hashes);
}
// Pairing/InMemorySessionStorage.cs
public sealed class InMemorySessionStorage : ISessionStorage { /* for tests and fallbacks */ }

// Pairing/SessionStore.cs
public sealed class SessionStore
{
    public SessionStore(ISessionStorage storage);   // loads hashes on construction
    // Single phone (MVP): a new session replaces all previous ones (raises Revoked first if there were any).
    // Token: 32 random bytes, base64url without padding. Stored: lowercase hex SHA-256 of the token.
    public string CreateSession();
    public bool Validate(string? token);            // constant-time hash compare; false for null/empty
    public bool HasSession { get; }
    public void RevokeAll();                        // clears, persists, raises Revoked (only if there was a session)
    public event Action? Revoked;
    // Thread-safe.
}
```
