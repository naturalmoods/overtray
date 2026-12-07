namespace Overtray.Core.Notifications;

public sealed record NotificationItem(long Id, string App, DateTimeOffset Time, IReadOnlyList<string> Lines);
