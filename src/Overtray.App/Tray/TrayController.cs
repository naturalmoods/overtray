using System.Diagnostics;
using Overtray.App.Web;
using Overtray.App.Windows;
using Overtray.Core.Pairing;

namespace Overtray.App.Tray;

internal sealed class TrayController : ApplicationContext
{
    private readonly PairingCodes _codes;
    private readonly SessionStore _sessions;
    private readonly NotificationWatcher _watcher;
    private readonly SseConnections _connections;
    private readonly UpdateCheck _updates;
    private readonly NotifyIcon _tray;
    // The amber link while the phone is connected, red while it is not.
    private readonly Icon _iconOnline = LoadIcon("overtray.ico");
    private readonly Icon _iconOffline = LoadIcon("overtray-offline.ico");
    private readonly Control _ui = new();
    private readonly ToolStripMenuItem _accessItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _phoneItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _revokeItem = new("Revoke pairing");
    private readonly ToolStripMenuItem _updateItem = new() { Available = false };
    private Version? _update;
    private PairingQrForm? _pairingForm;

    public TrayController(
        PairingCodes codes,
        SessionStore sessions,
        NotificationWatcher watcher,
        SseConnections connections,
        UpdateCheck updates)
    {
        _codes = codes;
        _sessions = sessions;
        _watcher = watcher;
        _connections = connections;
        _updates = updates;

        // Creating the handle installs the WinForms message loop for this thread, so background
        // events can be marshalled with BeginInvoke.
        _ = _ui.Handle;

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(
        [
            _accessItem,
            _phoneItem,
            _updateItem,
            new ToolStripSeparator(),
            Item("Notification access…", RequestAccess),
            Item("Pair phone", PairPhone),
            Item("Send test notification", _watcher.SendTestNotification),
            _revokeItem,
            new ToolStripSeparator(),
            Item("Quit", ExitThread),
        ]);
        menu.Opening += (_, _) => Refresh();
        _revokeItem.Click += (_, _) => Revoke();
        _updateItem.Click += (_, _) => OpenUpdate();

        _tray = new NotifyIcon
        {
            Icon = _iconOffline,
            Text = "Overtray",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.BalloonTipClicked += (_, _) => OpenUpdate();

        _watcher.AccessChanged += OnSourceChanged;
        _connections.Changed += OnSourceChanged;
        _updates.Found += OnUpdateFound;
        Refresh();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _watcher.AccessChanged -= OnSourceChanged;
            _connections.Changed -= OnSourceChanged;
            _updates.Found -= OnUpdateFound;
            _pairingForm?.Close();
            _tray.Visible = false;
            _tray.Dispose();
            _iconOnline.Dispose();
            _iconOffline.Dispose();
            _ui.Dispose();
        }

        base.Dispose(disposing);
    }

    // The size the tray draws at (16 px at 100 %, 24 at 150 %), picked from the .ico's sizes.
    private static Icon LoadIcon(string name)
    {
        using var stream = typeof(TrayController).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing icon resource {name}");
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    private static ToolStripMenuItem Item(string text, Action onClick)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => onClick();
        return item;
    }

    private void OnSourceChanged() => OnUi(Refresh);

    private void OnUi(Action action)
    {
        if (_ui.IsDisposed)
            return;

        if (_ui.InvokeRequired)
            _ui.BeginInvoke(action);
        else
            action();
    }

    private void OnUpdateFound(Version version) => OnUi(() =>
    {
        _update = version;
        _updateItem.Text = $"Update available: {version.ToString(3)}…";
        _updateItem.Available = true;
        _tray.ShowBalloonTip(10_000, "Overtray", $"Version {version.ToString(3)} is available. Click to open the release page.", ToolTipIcon.Info);
    });

    private void OpenUpdate()
    {
        if (_update is not null)
            Process.Start(new ProcessStartInfo(UpdateCheck.ReleasePage(_update).AbsoluteUri) { UseShellExecute = true });
    }

    private void Refresh()
    {
        string access = _watcher.Access switch
        {
            NotificationAccess.Granted => "Granted",
            NotificationAccess.Denied => "Denied",
            NotificationAccess.Unavailable => "Unavailable (no package identity)",
            _ => "Not requested",
        };

        _accessItem.Text = "Notification access: " + access;
        bool online = _sessions.HasSession && _connections.LiveCount > 0;
        _phoneItem.Text = !_sessions.HasSession
            ? "Phone: not paired"
            : online
                ? "Phone: paired, online"
                : "Phone: paired, offline";
        _tray.Icon = online ? _iconOnline : _iconOffline;
        _tray.Text = online ? "Overtray: phone online" : "Overtray: phone offline";
        _revokeItem.Enabled = _sessions.HasSession;
    }

    private async void RequestAccess()
    {
        NotificationAccess access = await _watcher.RequestAccessAsync();
        Refresh();

        // Packaged desktop apps often get no consent prompt (Unspecified), so the settings page is the way in.
        if (access is NotificationAccess.Granted or NotificationAccess.Unavailable)
            return;

        DialogResult open = MessageBox.Show(
            "Windows did not grant notification access. Open the notification privacy settings to allow Overtray?",
            "Overtray",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (open == DialogResult.Yes)
            Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true });
    }

    private void PairPhone()
    {
        if (_pairingForm is { IsDisposed: false })
        {
            _pairingForm.Activate();
            return;
        }

        PairingQrForm? form = PairingQrForm.TryCreate(_codes);
        if (form is null)
            return;

        _pairingForm = form;
        form.FormClosed += (_, _) => _pairingForm = null;
        form.Show();
    }

    private void Revoke()
    {
        if (!_sessions.HasSession)
            return;

        DialogResult answer = MessageBox.Show(
            "Revoke the paired phone? It has to be paired again.",
            "Overtray",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (answer != DialogResult.Yes)
            return;

        _sessions.RevokeAll();
        Refresh();
    }
}
