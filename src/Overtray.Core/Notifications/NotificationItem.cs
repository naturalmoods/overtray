namespace Overtray.Core.Notifications;

// IconId: key of the app's logo (the App serves it), null when there is none.
// Dismissed: no longer in the Windows notification center.
public sealed record NotificationItem(
    long Id,
    string App,
    DateTimeOffset Time,
    IReadOnlyList<string> Lines,
    string? IconId = null,
    bool Dismissed = false);
