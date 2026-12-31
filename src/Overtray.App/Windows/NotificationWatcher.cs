using Microsoft.Extensions.Logging;
using Overtray.Core.Events;
using Overtray.Core.Notifications;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Overtray.App.Windows;

internal enum NotificationAccess { Unknown, Granted, Denied, Unavailable }

internal sealed class NotificationWatcher : IDisposable
{
    // Reading the list costs CPU here and in the Windows notification services, more with every
    // notification in the center. So it is read when Windows reports a change; the safety interval
    // catches a missed event and changed text, which raises no event. PollInterval is for when
    // there are no events.
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SafetyInterval = TimeSpan.FromSeconds(30);
    // Changes come in groups: wait a little for the rest, and never read more often than MinGap.
    private static readonly TimeSpan ChangeDebounce = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FailureInterval = TimeSpan.FromSeconds(5);

    private readonly EventQueue _queue;
    private readonly AppIcons _icons;
    private readonly ILogger<NotificationWatcher> _log;
    private readonly TimeProvider _time;
    private readonly NotificationDedup _dedup;
    private readonly BurstLimiter _limiter;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private readonly SemaphoreSlim _changed = new(0);

    // The app of each notification in the center: reading AppInfo calls into Windows services, too
    // expensive to repeat on every poll.
    private readonly Dictionary<uint, (string Name, string? AppUserModelId)> _apps = [];

    // Dedup, BurstLimiter, _apps and these fields are only touched on the polling loop's thread.
    private UserNotificationListener? _subscribed;
    private bool _subscribeFailed;
    private bool _baselineTaken;
    private bool _mappingFailureLogged;
    private long _syntheticId;

    private int _access;
    private int _unavailableLogged;
    private bool _started;
    private bool _disposed;

    public NotificationWatcher(EventQueue queue, AppIcons icons, ILogger<NotificationWatcher> log, TimeProvider? time = null)
    {
        _queue = queue;
        _icons = icons;
        _log = log;
        _time = time ?? TimeProvider.System;
        _dedup = new NotificationDedup(_time);
        _limiter = new BurstLimiter(time: _time);
        _access = (int)QueryAccess();
    }

    public NotificationAccess Access => (NotificationAccess)Volatile.Read(ref _access);

    // Raised (on any thread) when Access changes.
    public event Action? AccessChanged;

    // Must be called on the UI (STA) thread.
    public async Task<NotificationAccess> RequestAccessAsync()
    {
        NotificationAccess next;
        try
        {
            var status = await UserNotificationListener.Current.RequestAccessAsync().AsTask().ConfigureAwait(false);
            _log.LogInformation("Notification access request returned {Status}", status);
            next = Map(status);
        }
        catch (Exception ex)
        {
            LogOnceUnavailable(ex);
            next = NotificationAccess.Unavailable;
        }

        SetAccess(next);
        return Access;
    }

    // Starts the polling loop on a background task. Idempotent.
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed)
                return;

            _started = true;
        }

        // The loop catches everything, so nobody has to observe the task.
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    // Shows a real Windows toast from this app, so the whole pipeline can be tested.
    public void SendTestNotification()
    {
        try
        {
            var document = new XmlDocument();
            document.LoadXml(
                "<toast><visual><binding template=\"ToastGeneric\">" +
                "<text>Overtray</text>" +
                $"<text>Test notification {_time.GetLocalNow():HH:mm:ss}</text>" +
                "</binding></visual></toast>");
            ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(document));
        }
        catch (Exception ex)
        {
            LogFailure("Test notification failed", ex);
        }
    }

    // Removes a notification from the Windows notification center at the phone's request; the next
    // read sees it gone and sends the usual notification-dismissed event.
    public bool Clear(long id)
    {
        // Negative ids are the phone-only "N more notifications" summaries.
        if (id is < 0 or > uint.MaxValue || Access != NotificationAccess.Granted)
            return false;

        try
        {
            UserNotificationListener.Current.RemoveNotification((uint)id);
            _log.LogInformation("Notification cleared from the phone");
            return true;
        }
        catch (Exception ex)
        {
            LogFailure("Clearing a notification failed", ex);
            return false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _cts.Cancel();
        }

        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var failures = 0;
        try
        {
            while (true)
            {
                var interval = failures >= 5 ? FailureInterval
                    : failures > 0 || _subscribed is null || _limiter.HasSuppressed ? PollInterval
                    : SafetyInterval;
                if (await _changed.WaitAsync(interval, ct).ConfigureAwait(false))
                {
                    await Task.Delay(ChangeDebounce, ct).ConfigureAwait(false);
                    while (_changed.Wait(0, ct))
                    {
                        // One read covers every change reported so far.
                    }
                }

                try
                {
                    await TickAsync().ConfigureAwait(false);
                    failures = 0;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures++;
                    LogFailure("Notification poll failed", ex);
                }

                await Task.Delay(MinGap, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
        finally
        {
            Unsubscribe();
        }
    }

    // Tried once per access grant: where Windows refuses the event, polling goes on as before.
    private void Subscribe()
    {
        if (_subscribed is not null || _subscribeFailed)
            return;

        try
        {
            var listener = UserNotificationListener.Current;
            listener.NotificationChanged += OnNotificationChanged;
            _subscribed = listener;
            _log.LogInformation("Notification change events on");
        }
        catch (Exception ex)
        {
            _subscribeFailed = true;
            LogFailure("Notification change events not available, polling instead", ex);
        }
    }

    private void Unsubscribe()
    {
        var listener = _subscribed;
        _subscribed = null;
        _subscribeFailed = false;
        if (listener is null)
            return;

        try
        {
            listener.NotificationChanged -= OnNotificationChanged;
        }
        catch (Exception ex)
        {
            LogFailure("Unsubscribing from notification changes failed", ex);
        }
    }

    // Runs on a Windows callback thread: only wakes the loop.
    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args) => _changed.Release();

    private async Task TickAsync()
    {
        SetAccess(QueryAccess());
        if (Access != NotificationAccess.Granted)
        {
            Unsubscribe();
            return;
        }

        // Before the read, so a change during it is not lost.
        Subscribe();

        var notifications = await UserNotificationListener.Current
            .GetNotificationsAsync(NotificationKinds.Toast)
            .AsTask()
            .ConfigureAwait(false);

        var ids = notifications.Select(notification => notification.Id).ToHashSet();
        foreach (var id in _apps.Keys.Where(id => !ids.Contains(id)).ToList())
            _apps.Remove(id);

        var items = new List<(NotificationItem Item, string? AppUserModelId)>(notifications.Count);
        foreach (var notification in notifications)
        {
            try
            {
                items.Add(Map(notification));
            }
            catch (Exception ex)
            {
                // One unreadable toast must not stop the poll; it stays until dismissed, so log it once.
                if (!_mappingFailureLogged)
                {
                    _mappingFailureLogged = true;
                    LogFailure("Notification mapping failed", ex);
                }
            }
        }

        if (!_baselineTaken)
        {
            // Notifications already in the notification center are never forwarded.
            foreach (var (item, _) in items)
                _dedup.AddBaseline(item);

            _baselineTaken = true;
            return;
        }

        var present = new List<long>(items.Count);
        foreach (var (item, appUserModelId) in items)
        {
            present.Add(item.Id);
            switch (_dedup.Observe(item))
            {
                case DedupResult.New:
                    if (_limiter.TryAcquire(item.App))
                        _queue.PublishNotification(item with { IconId = await _icons.LoadAsync(item.App, appUserModelId).ConfigureAwait(false) });
                    break;
                case DedupResult.Updated:
                    _queue.PublishNotificationUpdate(item with { IconId = _icons.IdFor(item.App) });
                    break;
            }
        }

        // Closed or cleared on the PC: the phone dims it.
        foreach (var id in _dedup.RetainOnly(present))
            _queue.PublishNotificationDismissed(id);

        foreach (var burst in _limiter.DrainSuppressed())
        {
            _queue.PublishNotification(new NotificationItem(
                --_syntheticId,
                burst.App,
                _time.GetUtcNow(),
                [$"{burst.Count} more notifications"],
                _icons.IdFor(burst.App)));
        }
    }

    private (string Name, string? AppUserModelId) AppOf(UserNotification notification)
    {
        if (_apps.TryGetValue(notification.Id, out var known))
            return known;

        var app = "Unknown app";
        string? appUserModelId = null;
        try
        {
            var info = notification.AppInfo;
            appUserModelId = info.AppUserModelId;
            var name = info.DisplayInfo.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
                app = name;

            _apps[notification.Id] = (app, appUserModelId);
        }
        catch (Exception)
        {
            // Apps can be uninstalled or restricted while their toast is still in the center. Not
            // kept, so a passing failure does not leave the notification nameless.
        }

        return (app, appUserModelId);
    }

    private (NotificationItem Item, string? AppUserModelId) Map(UserNotification notification)
    {
        var (app, appUserModelId) = AppOf(notification);

        var lines = new List<string>();
        var binding = notification.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
        if (binding is not null)
        {
            foreach (var text in binding.GetTextElements())
            {
                if (!string.IsNullOrEmpty(text.Text))
                    lines.Add(text.Text);
            }
        }

        return (new NotificationItem(notification.Id, app, notification.CreationTime, lines), appUserModelId);
    }

    private NotificationAccess QueryAccess()
    {
        try
        {
            return Map(UserNotificationListener.Current.GetAccessStatus());
        }
        catch (Exception ex)
        {
            LogOnceUnavailable(ex);
            return NotificationAccess.Unavailable;
        }
    }

    private static NotificationAccess Map(UserNotificationListenerAccessStatus status) => status switch
    {
        UserNotificationListenerAccessStatus.Allowed => NotificationAccess.Granted,
        UserNotificationListenerAccessStatus.Denied => NotificationAccess.Denied,
        _ => NotificationAccess.Unknown,
    };

    private void SetAccess(NotificationAccess next)
    {
        if ((NotificationAccess)Interlocked.Exchange(ref _access, (int)next) == next)
            return;

        AccessChanged?.Invoke();
    }

    private void LogOnceUnavailable(Exception ex)
    {
        if (Interlocked.Exchange(ref _unavailableLogged, 1) == 0)
            LogFailure("Notification listener unavailable", ex);
    }

    private void LogFailure(string what, Exception ex) =>
        _log.LogWarning("{What}: {Type} (0x{HResult:X8})", what, ex.GetType().Name, ex.HResult);
}
