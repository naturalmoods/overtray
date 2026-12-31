# Overtray

[Magyarul: README.hu.md](README.hu.md)

Your Windows tray, extended to an old Android phone: notifications, volume, audio output
and a few PC controls, in the phone's browser.

Overtray runs in the Windows tray. Every notification that reaches the Windows
notification center appears as a large card in the browser of an Android phone you keep
on a charger. The same page sets the PC's volume and the monitors' brightness, and a menu
in the top bar switches the audio output between speakers, headphones and HDMI, shows the
desktop, plays or pauses the media and turns the screens off. Under the volume dial the
page shows what the PC plays, with previous and next; the top bar shows the PC's CPU,
memory, GPU and network load, and a notification can be cleared on the PC from the phone.
No Android app, no account, no cloud: the phone talks to the PC over your own Tailscale
network.

<p>
  <img src="docs/videos/connect-animation.gif" width="260" alt="The phone page loses the PC, connects again and opens onto the notifications and the volume dial">
  <img src="docs/screenshots/2-landscape.png" width="540" alt="The phone page in landscape">
</p>

The connection animation as a video: [connect-animation.mp4](docs/videos/connect-animation.mp4).

## How it works

- A small .NET 10 tray app on the PC reads the Windows notification center whenever Windows
  reports a change, and keeps the recent events in memory.
- A web server in the same process listens on `127.0.0.1` only.
- `tailscale serve` publishes it as `https://<pc-name>.<tailnet>.ts.net` with a real
  certificate, reachable only from your tailnet.
- The phone opens one page, subscribes to Server-Sent Events and reconnects by itself.

Nothing to install on the phone besides Tailscale and a browser.

## Requirements

- Windows 11 on the PC.
- Tailscale on the PC and on the phone, both signed in to the same tailnet.
- An Android phone with Chrome. Any modern browser on the tailnet works; the screen wake
  lock and vibration are Chrome/Android specific.
- HTTPS certificates enabled for the tailnet (one switch in the Tailscale admin console).

## Install

1. Enable **HTTPS Certificates** in the Tailscale admin console (DNS page).
2. Run `tailscale serve --bg http://127.0.0.1:47800` on the PC, or
   `scripts/tailscale-serve.ps1`.
3. Import `overtray.cer` from the release into **Local Machine → Trusted People** (once,
   as administrator).
4. Install the `.msix` from the latest GitHub Release.
5. Right-click the tray icon → **Notification access** → allow.
6. Right-click the tray icon → **Pair phone**, scan the QR code with the phone.

The QR code is valid for two minutes and for one pairing. The session lasts a year and
survives a PC restart; revoke it any time from the tray menu.

Details, the phone-side battery settings and troubleshooting: [docs/SETUP.md](docs/SETUP.md).
The developer setup is in [docs/SETUP.md#developers](docs/SETUP.md#developers).

## Privacy

- Notifications live in RAM only. The PC keeps the last 30, the phone page displays them
  and stores nothing. No notification text is written to disk or to the logs.
- The web server listens on loopback, and the only way in is Tailscale. `tailscale funnel`
  is never used, so nothing is reachable from the internet.
- Pairing is a single-use QR code. The session is a revocable, HttpOnly cookie; revoke it
  from the tray menu.
- Once a day the tray app asks GitHub (`api.github.com`) for the latest release, sending
  only its own version, and offers the release page in the tray menu when a newer one is
  out. Nothing is downloaded or installed by itself.
- A ts.net certificate appears in public Certificate Transparency logs, together with the
  machine name. Use a non-descriptive machine name; see [docs/SETUP.md](docs/SETUP.md).

## Build from source

Needs the .NET 10 SDK.

```bash
# Core logic and tests, anywhere: Linux, macOS, Windows
dotnet test tests/Overtray.Core.Tests -c Release

# Compile check of the Windows app on Linux (EnableWindowsTargeting is set in the csproj)
dotnet build src/Overtray.App -c Release

# On Windows: build, sign and print the install command for a dev package
pwsh -File packaging/build-msix.ps1 -Dev
```

The notification listener requires package identity, so `dotnet run` is not enough for the
app: build the dev MSIX, then `Add-AppxPackage` it. The dev certificate and the Tailscale
steps are in [docs/SETUP.md#developers](docs/SETUP.md#developers).

The design is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), the look in
[docs/DESIGN.md](docs/DESIGN.md), the public Core API in
[docs/CORE-API.md](docs/CORE-API.md).

## Project

- [Contributing](CONTRIBUTING.md)
- [Security policy](SECURITY.md)
- [Changelog](CHANGELOG.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)
- [Magyar README](README.hu.md)

## License

MIT, see [LICENSE](LICENSE).
