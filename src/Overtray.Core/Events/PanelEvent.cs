using Overtray.Core.Audio;
using Overtray.Core.Notifications;

namespace Overtray.Core.Events;

public static class PanelEventTypes
{
    public const string Notification = "notification";
    public const string NotificationUpdate = "notification-update";
    public const string NotificationDismissed = "notification-dismissed";
    public const string Audio = "audio";
    public const string Reset = "reset";
}

public sealed record PanelEvent(long Seq, string Type, string Data, DateTimeOffset At);

public sealed record StateSnapshot(
    string InstanceId,
    long Seq,
    IReadOnlyList<NotificationItem> Notifications,
    AudioState Audio);
