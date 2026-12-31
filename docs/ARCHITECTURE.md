# Overtray – Architecture

> Your Windows tray, extended over to an old Android phone: notifications and an audio-output switcher, in the phone's browser.

## 1. Goals and scope

### MVP

- **Every new notification** that reaches the Windows notification center shows up on the phone, with no per-app filtering: source app, time, text.
- **Recent notifications:** the last 30 stay on the page, grouped by app, in a list that scrolls.
- **Audio-output switcher:** the phone shows the PC's active output device and switches between devices (speakers, headphones, HDMI) with one tap.
- Banners and sounds can be turned off per app on the PC, so notifications only "pop up" on the phone.

### Out of scope for the MVP

- Replying to or acting on notifications from the phone.
- A native Android app, lock-screen notifications.
- Multiple PCs or multiple phones.
- Access from outside the user's Tailscale network.

## 2. Decisions

| Topic | Decision | Reason |
|---|---|---|
| Language, runtime | C#, .NET 10 | Microsoft's notification-listener samples are C#, MSIX tooling is .NET-centric, and the code reused from PhoneBox is C#. |
| Windows UI | WinForms tray icon (`NotifyIcon`) | Smallest possible tray app. The access request needs a UI thread, which WinForms provides. |
| Web server | Embedded ASP.NET Core (Kestrel), bound to `127.0.0.1` only | Runs in the same process as the tray app. |
| Phone | A single HTML/CSS/JS page, no framework, no build step | No native Android app. |
| Real-time updates | Server-Sent Events (SSE) with sequence-numbered events | One-way stream, the browser reconnects on its own. |
| HTTPS and network | `tailscale serve` with a ts.net certificate | Real HTTPS without certificate management. Not reachable from outside the tailnet. |
| Packaging | MSIX (`makeappx`, `signtool`) | The notification-listener API requires package identity. |
| Reused code | PhoneBox (MIT): audio-output switching, event-queue pattern, data-handling principle | See section 11. |
| Fallback HTTPS path | Own subdomain pointing to the PC's LAN IP, Let's Encrypt via DNS-01 | If running the Tailscale VPN on the phone is a problem. |
| Repository language | English everywhere (code, comments, docs, issues, the phone page and the tray app), README in English and Hungarian | Open-source project. |
| License | MIT | Compatible with PhoneBox, NAudio and QRCoder (all MIT). |

## 3. Architecture

```
┌──────────────────────── Windows 11 PC ────────────────────────┐
│                                                                │
│  Windows notification center         Windows Core Audio        │
│        │ GetNotificationsAsync            │ MMDevice API        │
│        ▼ (on change, or 30 s)             ▼ + IPolicyConfig     │
│  ┌─────────────────────┐        ┌──────────────────────┐       │
│  │ NotificationWatcher │        │ AudioOutputService   │       │
│  └─────────┬───────────┘        └──────────┬───────────┘       │
│            ▼                               ▼                   │
│        ┌──────────────────────────────────────┐                │
│        │ EventQueue (sequence-numbered, RAM)  │                │
│        └──────────────────┬───────────────────┘                │
│                           ▼                                    │
│  ┌───────────────┐   ┌─────────────────────────────┐           │
│  │ TrayController│──▶│ WebHost (Kestrel 127.0.0.1) │           │
│  │ QR, test,     │   │ /api/state  /api/events     │           │
│  │ status        │   │ /api/audio  /api/pair       │           │
│  └───────────────┘   └──────────────┬──────────────┘           │
│                                     │ http://127.0.0.1:47800   │
│                      ┌──────────────┴──────────────┐           │
│                      │ tailscale serve (HTTPS 443) │           │
│                      └──────────────┬──────────────┘           │
└─────────────────────────────────────┼──────────────────────────┘
                                      │ WireGuard (tailnet)
                     https://<pc-name>.<tailnet>.ts.net
                                      │
┌─────────────────────────────────────┼──────────────────────────┐
│ Android phone on a charger          ▼                          │
│   Tailscale app (VPN)  →  Chrome: index.html                   │
│   EventSource /api/events, Wake Lock, notification list,       │
│   volume dial, brightness slider, PC menu                      │
└────────────────────────────────────────────────────────────────┘
```

## 4. Components

### 4.1 Windows side (`Overtray.App`)

**NotificationWatcher**
- On startup, `UserNotificationListener.Current.GetAccessStatus()`. Without access, a tray-menu item calls `RequestAccessAsync()` on the UI thread.
- On startup it records the IDs of the notifications already present (baseline) and never forwards those.
- On `NotificationChanged`, and at least every 30 seconds, it calls `GetNotificationsAsync(NotificationKinds.Toast)`. A new ID becomes an event:
  - source: `AppInfo.DisplayInfo.DisplayName`, read once per notification (it calls into Windows services, too expensive to repeat on every poll)
  - time: `CreationTime`
  - text: `Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric).GetTextElements()`, lines kept in their original order
  - icon: the Start menu entry `shell:AppsFolder\<AppInfo.AppUserModelId>` through `IShellItemImageFactory` (64×64, encoded as PNG), read once per app name on an STA thread and kept in memory (`AppIcons`). Unlike `AppDisplayInfo.GetLogo`, this works for classic Win32 apps such as Thunderbird too. Windows hands a listener no images or buttons from the toast itself, so avatars and actions cannot be shown.
- De-duplication by ID and content hash. Same ID with changed content becomes a `notification-update` event.
- An ID that disappears from the notification center (closed, cleared or expired on the PC) becomes a `notification-dismissed` event, unless the same content is still there under a new ID (an app that removed and re-added its toast).
- Per-app burst limit (PhoneBox pattern): at most 10 items per 10 seconds, the rest summarized.
- Reading the list is the main CPU cost of the app (about 70 ms with 45 notifications in the center, plus the Windows services behind it), so it is not polled quickly. Changes are grouped (200 ms) and the reads are at least 1 second apart. The 30-second read catches a missed event and updated toast data (`ToastNotifier.Update`), which raises no event. Without access to the event it reads about every 4 seconds (a 3-second wait plus the gap), also while a burst summary is due.

**AudioOutputService** (based on PhoneBox `ControlDeck.Native.cs`)
- Active output devices and the default output: NAudio `MMDeviceEnumerator`.
- Switching: `IPolicyConfig.SetDefaultEndpoint(id, role)` for all three roles (console, multimedia, communications), then read back to confirm.
- Change detection: `IMMNotificationClient` (`OnDefaultDeviceChanged`, device added or removed) emits an `audio` event.
- Risk: `IPolicyConfig` is an undocumented interface.

**EventQueue** (`Overtray.Core`)
- Monotonic sequence number (`seq`), at most 200 events, nothing older than 60 seconds is replayed on reconnect.
- Keeps the last 30 notifications (history) and the current audio state separately. `/api/state` serves these.
- `instanceId`: generated at process start. If the phone sees a different one than before, it fetches the full state without re-flashing old cards.

**Pairing / SessionStore** (`Overtray.Core`)
- The "Pair phone" tray item shows a QR code (QRCoder): `https://<pc>.ts.net/pair#<code>`. The code is 6 random bytes, valid for 2 minutes, single use.
- Successful pairing sets a session cookie: `HttpOnly`, `Secure`, `SameSite=Strict`, 1 year. A cookie because `EventSource` cannot send custom headers.
- Session **hashes** are stored DPAPI-protected in the package's `LocalState` folder, so a PC restart does not require re-pairing. Notifications never touch the disk.
- Tray menu: revoke the paired phone. Revocation also closes the live SSE connection.

**WebHost**
- Kestrel listens on `127.0.0.1:47800` only.
- **No "localhost is trusted" shortcut.** Because of `tailscale serve`, every request arrives from localhost, so every endpoint checks the session (except `/pair`).
- Static files from `wwwroot`.

**TrayController**
- Menu: connection status (access granted, paired phone online), Pair phone, Send test notification, Revoke pairing, Quit.
- Update check (`UpdateCheck`): a minute after start and then once a day, `GET https://api.github.com/repos/naturalmoods/overtray/releases/latest` with only `Overtray/<version>` as the User-Agent. A newer `vX.Y.Z` tag shows "Update available" in the menu and a balloon; both open the release page, built from the tag, never taken from the answer. Nothing is downloaded.
- Single instance (mutex). Starts at sign-in through an MSIX `StartupTask`.

**Logging**
- File log in `LocalState\logs`, kept for 7 days. Counts, states and error codes only. Never notification text.

### 4.2 Phone side (`wwwroot`)

- `index.html`, `app.js`, `style.css`, no framework, dark theme.
- On load `GET /api/state`, then `EventSource('/api/events')`. On reconnect the browser sends `Last-Event-ID` automatically.
- Notifications: grouped by app, a group in the order of its newest notification, with a count when it holds more than one. The newest group as a large card (app icon, app, time, text), the others as rows with the icon, app name and time above one line of text. A tap (or Enter) opens a bottom sheet with the full text of every notification of that app, and a "Clear on PC" button that removes them from the Windows notification center; "Clear all on PC" under the list does the same for every app. A notification closed, cleared or expired on the PC stays, dimmed and marked "Cleared"; the newest flashes on arrival, optional vibration (`navigator.vibrate`). Fonts: Geist for text, Geist Mono for uppercase labels and times (both self-hosted, OFL).
- The list scrolls in place when it is longer than its space, with a fade at the bottom while more is below. Upright it sits above the dial; on a phone on its side it fills the left column and the dial stands on the right. Short screens shrink the dial and the newest card's line count.
- Connection screen: while not live the page is hidden and a big link icon sits alone in the middle of the dark screen: red broken link when lost; while connecting, yellow with the halves pulled apart, drifting slightly back and forth with a soft colour pulse so they never stand still. Tapping it reconnects at once instead of waiting for the backoff. Connecting is the only slow part. On connect everything is quick and overlapping, with no pause: `playJoin` slides the halves fast into each other (from red they first snap back and turn yellow, flowing straight into the slide); the turn onto the diagonal, going green as the bar fills in, starts while they are still sliding; `revealApp` starts shrinking the link (slow start, fast end) while it turns and opens the page through a growing circular mask with a feathered edge (the `--reveal-r` custom property on `#app`), with a faint amber glow on that soft edge; the circle grows to just past the corners, then the mask is dropped. Each part of the page fades in and slides up when the circle reaches it, staggered in that order and never two at once (cards drawn during the reveal wait for it too). Skipped with reduced motion. `docs/videos/connect-animation.mp4` shows it.
- Top bar: the brand with a small green link while connected, the PC menu circle in the middle, and the PC load at the right edge: CPU, RAM, GPU, and the network down and up on screens wider than 820 px, each behind a Phosphor icon (the words are there for screen readers).
- Audio output: a rotary volume dial (drag around the ring, or arrow keys; ARIA slider) for the default device; a tap on the readout in its middle mutes or unmutes (`POST /api/audio/volume`). The PC menu's speaker circle opens a bottom sheet listing the devices (`POST /api/audio/default`).
- Now playing: a strip under the dial with the cover, title and artist of what the PC plays, and previous, play/pause and next buttons (`POST /api/pc/{previous|play-pause|next}`), and a thin line along its bottom edge for the position when the player reports one; hidden while no player has a track.
- Monitor brightness: a slider under the dial, one value for all monitors (`POST /api/pc/brightness`), read on load and whenever the page comes back; hidden when no monitor takes it.
- PC menu: the circle in the top bar splits into four (show desktop, play/pause, audio output, screen off) under an SVG goo filter. The displayed state follows the confirming `audio` event; the controls stay hidden until the first state arrives.
- Installable as a web app (`manifest.json`, `display: fullscreen`): "Add to Home screen" / "Install app" from the browser menu.
- Keep awake: `navigator.wakeLock.request('screen')`, re-requested on `visibilitychange`. Fallback: Android developer option "Stay awake while charging".
- Night shade: between 21:00 and 07:00 (phone time) the page fades to near black after a minute without a touch; a tap or a new notification lights it again. New notifications do not vibrate in those hours. A page cannot set the backlight, so the phone's own brightness setting still matters.
- UI language: English only. Strings in one small dictionary in `app.js`.

## 5. API

Every endpoint requires the session cookie, except `/pair`, `POST /api/pair` and `/healthz`.

| Method, path | Description |
|---|---|
| `GET /` | `index.html` |
| `GET /pair` | Pairing page, posts the `#code` fragment to `POST /api/pair` |
| `POST /api/pair` | `{"code":"..."}` → sets the cookie, `204` |
| `GET /api/state` | Full state |
| `GET /api/events` | SSE stream |
| `POST /api/audio/default` | `{"deviceId":"..."}` → `202`, the result arrives as an `audio` event |
| `POST /api/audio/volume` | `{"volume":0.5}` and/or `{"muted":true}` (default device, volume 0..1) → `202`, the result arrives as an `audio` event |
| `POST /api/notifications/{id}/clear` | Removes the notification from the Windows notification center (`UserNotificationListener.RemoveNotification`); JSON only like the audio endpoints. `204`, or `503` when Windows did not take it or the id is a summary (negative). The `notification-dismissed` event follows with the next poll |
| `GET /api/icons/{iconId}` | App icon (PNG) for a notification's `iconId`, `404` when unknown; cached for a day |
| `POST /api/pc/{action}` | A fixed list of desktop actions, any other name is `404`: `desktop` shows the desktop or brings the windows back (the taskbar's own Win+D command, `WM_COMMAND` 407 to `Shell_TrayWnd`; `Shell.Application.ToggleDesktop` returned success from the app and did nothing), `screen-off` turns the displays off (`SC_MONITORPOWER` posted to all windows), `play-pause`, `next` and `previous` press the media keys. JSON only like the audio endpoints; `204`, or `503` when Windows did not take it. The phone never names a program or command |
| `POST /api/pc/brightness` | `{ "value": 0..100 }`: one brightness for every monitor that takes it over DDC/CI (`dxva2` `SetMonitorBrightness`, scaled to each monitor's own range); monitors that do not answer are skipped, `503` when none does. No laptop panel yet (that needs WMI) |
| `GET /api/pc/state` | `{ playing, desktopShown, screenOn, brightness }`, read on load, when the page comes back and when the PC menu opens, so the circles show what a press will do: whether the media session Windows sends the media keys to is playing (`GlobalSystemMediaTransportControlsSessionManager`), whether the desktop is in front (foreground window class `WorkerW` or `Progman`, as after Win+D), and whether the displays are on (`GUID_CONSOLE_DISPLAY_STATE` power notifications; the screen-off circle is faded and disabled while they are off). `brightness` is the average of the monitors that answer, or `null` (the slider under the dial is hidden) |
| `GET /api/media` | The track of the media session Windows sends the media keys to: `{ title, artist, playing, art, progress }`, or `null` when there is none (`GlobalSystemMediaTransportControlsSessionManager`). `art` is a key for `/api/media/art/{art}`, or `null`. `progress` is `{ position, duration }` in seconds, or `null` when the player reports no usable timeline. Polled with `/api/system` while the page is live and visible. Titles are never logged |
| `GET /api/media/art/{key}` | The cover of the current track (PNG, JPEG or BMP, sniffed, at most 2 MB), read once per track and kept in memory; `404` once the track has changed |
| `GET /api/meter` | SSE of the default output's peak level as `data: 0..100`, sampled every 50 ms and sent only when it changes (`IAudioMeterInformation`, no audio capture). Open only while the page is live and visible, closed on revoke like `/api/events`; makes the lit ticks reach out with the music and the halo swell |
| `GET /api/system` | PC load `{ cpu, memory, gpu, down, up }`: `cpu`, `memory` and `gpu` 0..1 (`GetSystemTimes` between polls at least 1 s apart, `GlobalMemoryStatusEx`; `gpu` as Task Manager shows it, the busiest engine type of the `GPU Engine` performance counters through PDH, `null` without them), `down` and `up` in bytes per second over the adapters with a default gateway (so the Tailscale and Hyper-V adapters do not count the same traffic twice). The page polls it every 2 s while live and visible; not an event, so it never crowds notifications out of the replay buffer |
| `GET /healthz` | `200`, no body (tray and Tailscale checks) |

`GET /api/state` response:

```json
{
  "instanceId": "b1f3…",
  "seq": 1042,
  "notifications": [
    { "id": 381, "app": "Outlook", "time": "2026-12-05T19:41:03Z", "lines": ["Anna Smith", "Tomorrow's meeting"], "iconId": "3f2a9c0d1b7e5a46", "dismissed": false }
  ],
  "audio": {
    "defaultId": "{0.0.0.00000000}.{…}",
    "devices": [ { "id": "{0.0.0.00000000}.{…}", "name": "Speakers (Realtek)" } ],
    "volume": 0.42,
    "muted": false
  }
}
```

SSE events:

```
id: 1043
event: notification
data: {"id":382,"app":"Teams","time":"…","lines":["…"],"iconId":null,"dismissed":false}

id: 1044
event: notification-dismissed
data: {"id":381}

id: 1045
event: audio
data: {"defaultId":"…","devices":[…],"volume":0.42,"muted":false}

event: reset
data: {"instanceId":"…"}
```

Event types: `notification`, `notification-update`, `notification-dismissed`, `audio`, `reset`, plus a `: keepalive` comment line every 20 seconds.

## 6. Security and data handling

- **Network:** Kestrel listens on loopback only. The only way in is `tailscale serve`, so only devices on the tailnet. `tailscale funnel` must never be used.
- **Authentication:** single-use QR pairing, then a revocable session cookie. Optional second layer: check the `Tailscale-User-Login` header that `tailscale serve` adds.
- **Data:** notifications live only in the PC's memory, the last 30 in the phone's DOM. The phone stores nothing in `localStorage`.
- **CT logs:** the ts.net certificate puts the PC's Tailscale name into public Certificate Transparency logs. Document this for users and recommend a non-descriptive machine name.
- **Signing keys:** private keys live only in GitHub secrets and on the maintainer's machine.
- `SECURITY.md` describes private vulnerability reporting (GitHub Security Advisories).

## 7. Repository layout

```
overtray/
├─ .github/
│  ├─ workflows/
│  │  ├─ ci.yml                  # every push and PR: tests, build, unsigned MSIX
│  │  └─ release.yml             # v* tag: signed MSIX, GitHub Release
│  ├─ ISSUE_TEMPLATE/
│  │  ├─ bug_report.yml
│  │  └─ feature_request.yml
│  ├─ PULL_REQUEST_TEMPLATE.md
│  └─ dependabot.yml             # NuGet and GitHub Actions updates
├─ docs/
│  ├─ ARCHITECTURE.md            # this file
│  ├─ SETUP.md                   # Tailscale, certificate trust, phone settings
│  └─ screenshots/               # screenshots for the READMEs
├─ src/
│  ├─ Overtray.Core/            # platform-independent, builds and tests on Linux
│  │  ├─ Events/
│  │  │  ├─ EventQueue.cs
│  │  │  └─ PanelEvent.cs
│  │  ├─ Notifications/
│  │  │  ├─ NotificationItem.cs
│  │  │  ├─ NotificationDedup.cs
│  │  │  └─ BurstLimiter.cs
│  │  ├─ Pairing/
│  │  │  ├─ PairingCodes.cs
│  │  │  └─ SessionStore.cs      # hashed sessions behind a storage interface
│  │  └─ Overtray.Core.csproj   # net10.0
│  └─ Overtray.App/             # Windows-only, net10.0-windows10.0.19041.0
│     ├─ Windows/
│     │  ├─ NotificationWatcher.cs
│     │  ├─ AudioOutputService.cs   # adapted from PhoneBox, MIT header kept
│     │  ├─ PolicyConfig.cs         # IPolicyConfig COM declaration
│     │  └─ DpapiSessionFile.cs
│     ├─ Web/
│     │  ├─ WebHost.cs
│     │  ├─ Endpoints.cs
│     │  └─ SessionAuth.cs
│     ├─ Tray/
│     │  ├─ TrayController.cs
│     │  └─ PairingQrForm.cs
│     ├─ wwwroot/
│     │  ├─ index.html
│     │  ├─ pair.html
│     │  ├─ app.js
│     │  └─ style.css
│     ├─ Program.cs
│     └─ Overtray.App.csproj
├─ tests/
│  └─ Overtray.Core.Tests/      # xUnit
├─ packaging/
│  ├─ AppxManifest.xml           # template with {Version} and {Publisher} placeholders
│  ├─ Assets/                    # StoreLogo, Square44x44, Square150x150 PNGs
│  └─ build-msix.ps1             # staging, makeappx pack, signtool sign
├─ scripts/
│  ├─ new-dev-cert.ps1           # create a self-signed signing cert, export PFX and CER
│  ├─ install-dev-cert.ps1       # import the CER into LocalMachine\TrustedPeople
│  └─ tailscale-serve.ps1        # configure tailscale serve for port 47800
├─ Directory.Build.props         # shared: Nullable, TreatWarningsAsErrors, version
├─ global.json                   # pinned .NET SDK
├─ Overtray.slnx
├─ .editorconfig
├─ CHANGELOG.md
├─ CONTRIBUTING.md
├─ SECURITY.md
├─ THIRD-PARTY-NOTICES.md        # PhoneBox, NAudio, QRCoder licenses
├─ LICENSE                       # MIT
├─ README.md                     # English, links to README.hu.md
└─ README.hu.md                  # Hungarian, links back to README.md
```

Why `Core` and `App` are split: most of the logic (event queue, de-duplication, pairing) can be developed and tested without Windows, on a Linux dev machine and a Linux CI runner. `App` is only the thin Windows layer.

### `AppxManifest.xml` essentials

```xml
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
  xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap3 uap5 rescap">

  <Identity Name="Overtray" Publisher="{Publisher}" Version="{Version}" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>Overtray</DisplayName>
    <PublisherDisplayName>Overtray contributors</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="en-us" />
  </Resources>

  <Applications>
    <Application Id="App" Executable="Overtray.App.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="Overtray" Description="Windows notifications on your old phone"
        BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png"
        Square44x44Logo="Assets\Square44x44Logo.png" />
      <Extensions>
        <uap5:Extension Category="windows.startupTask">
          <uap5:StartupTask TaskId="OvertrayStartup" Enabled="true" DisplayName="Overtray" />
        </uap5:Extension>
      </Extensions>
    </Application>
  </Applications>

  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
    <uap3:Capability Name="userNotificationListener" />
  </Capabilities>
</Package>
```

`Publisher` must match the signing certificate's subject exactly (for example `CN=Overtray Dev`).

## 8. Development environment

| Task | Where |
|---|---|
| `Overtray.Core` development and tests | Linux dev machine, `dotnet test` |
| `Overtray.App` compile check | On Linux with `-p:EnableWindowsTargeting=true`, expected to compile (to be verified), cannot run |
| Running, notification and audio probes | Windows 11 PC |
| Phone page | Chrome on the Android phone, desktop Chrome on the ts.net address during development |

First-time setup on the Windows PC:

1. `scripts/new-dev-cert.ps1` → `overtray-dev.pfx` and `overtray-dev.cer`.
2. `scripts/install-dev-cert.ps1` (as admin) → imports the CER into `LocalMachine\TrustedPeople`.
3. Tailscale admin console: DNS → enable HTTPS Certificates.
4. `scripts/tailscale-serve.ps1`, essentially `tailscale serve --bg http://127.0.0.1:47800` (verify the exact syntax with `tailscale serve --help` for the installed version).
5. Phone: install the Tailscale app and sign in to the same tailnet.

Fast dev loop without full packaging: `dotnet run` is not enough because the notification listener needs package identity. Use `packaging/build-msix.ps1 -Dev` (signed with the dev certificate from `Cert:\CurrentUser\My`), then `Add-AppxPackage`. If that turns out to be slow, switch to "packaging with external location" (sparse package), which gives the plain `bin` folder a package identity.

## 9. CI/CD

### 9.1 Overview

```
push / PR ──▶ ci.yml
              ├─ core   (ubuntu-latest):  restore → build → test
              └─ app    (windows-latest): build → publish → unsigned MSIX → artifact

tag v1.2.3 ──▶ release.yml (windows-latest)
              ├─ version from tag: 1.2.3.0
              ├─ test, publish
              ├─ MSIX packaging, signing (PFX from secret), timestamp
              └─ GitHub Release: .msix + .cer (public part) + SHA256SUMS
```

### 9.2 `ci.yml`

```yaml
name: CI
on:
  push:
    branches: [main]
  pull_request:

jobs:
  core:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          global-json-file: global.json
      - run: dotnet test tests/Overtray.Core.Tests -c Release

  app:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          global-json-file: global.json
      - run: dotnet build Overtray.slnx -c Release
      - run: dotnet publish src/Overtray.App -c Release -r win-x64 --self-contained -o out/app
      - shell: pwsh
        run: ./packaging/build-msix.ps1 -AppDir out/app -Version 0.0.0.0 -Publisher "CN=Overtray Dev" -Unsigned
      - uses: actions/upload-artifact@v4
        with:
          name: msix-unsigned
          path: out/*.msix
          retention-days: 7
```

The unsigned MSIX cannot be installed, but it proves that the manifest and the package are valid.

### 9.3 `release.yml`

```yaml
name: Release
on:
  push:
    tags: ['v*']

permissions:
  contents: write

jobs:
  release:
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          global-json-file: global.json

      - name: Version
        shell: pwsh
        run: |
          $v = "${{ github.ref_name }}".TrimStart('v') + '.0'
          "MSIX_VERSION=$v" >> $env:GITHUB_ENV

      - run: dotnet test tests/Overtray.Core.Tests -c Release
      - run: dotnet publish src/Overtray.App -c Release -r win-x64 --self-contained -p:Version=${{ github.ref_name }} -o out/app

      - name: Certificate
        shell: pwsh
        env:
          PFX_B64: ${{ secrets.SIGNING_PFX_BASE64 }}
        run: '[IO.File]::WriteAllBytes("$env:RUNNER_TEMP\sign.pfx", [Convert]::FromBase64String($env:PFX_B64))'

      - name: Package and sign MSIX
        shell: pwsh
        env:
          PFX_PASSWORD: ${{ secrets.SIGNING_PFX_PASSWORD }}
        run: >
          ./packaging/build-msix.ps1 -AppDir out/app -Version $env:MSIX_VERSION
          -Publisher "${{ vars.MSIX_PUBLISHER }}"
          -PfxPath "$env:RUNNER_TEMP\sign.pfx" -PfxPassword $env:PFX_PASSWORD

      - name: Checksums
        shell: pwsh
        run: Get-FileHash out/*.msix, packaging/overtray.cer -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLower())  $(Split-Path $_.Path -Leaf)" } | Set-Content out/SHA256SUMS

      - name: GitHub Release
        env:
          GH_TOKEN: ${{ github.token }}
        run: gh release create ${{ github.ref_name }} out/*.msix packaging/overtray.cer out/SHA256SUMS --generate-notes

      - name: Clean up
        if: always()
        shell: pwsh
        run: Remove-Item "$env:RUNNER_TEMP\sign.pfx" -ErrorAction SilentlyContinue
```

Later: an `arm64` build as a matrix entry (`-r win-arm64`, `ProcessorArchitecture="arm64"`), and build-provenance attestation (`actions/attest-build-provenance`).

### 9.4 `build-msix.ps1` steps

1. Locate the newest Windows SDK `makeappx.exe` and `signtool.exe` under `C:\Program Files (x86)\Windows Kits\10\bin\<version>\x64\`.
2. Copy the `publish` output, the `Assets` folder and the manifest into a staging folder, replacing the `{Version}` and `{Publisher}` placeholders.
3. `makeappx pack /d <staging> /p out\Overtray_<version>_x64.msix /o`
4. Unless `-Unsigned`: `signtool sign /fd SHA256 /f <pfx> /p <password> /tr http://timestamp.digicert.com /td SHA256 <msix>`. Without `-PfxPath`, `/s My /sha1 <thumbprint>` of the `<Publisher>` certificate in `Cert:\CurrentUser\My` replaces `/f` and `/p`.

### 9.5 Secrets and variables

| Name | Kind | Content |
|---|---|---|
| `SIGNING_PFX_BASE64` | secret | The signing PFX, base64-encoded |
| `SIGNING_PFX_PASSWORD` | secret | PFX password |
| `MSIX_PUBLISHER` | variable | Certificate subject, e.g. `CN=Overtray Dev` |

The `.cer` (public key only) can live in the repo under `packaging/`.

### 9.6 Versioning

- SemVer tags: `v1.2.3` → MSIX version `1.2.3.0` (MSIX needs four parts, the fourth is always 0).
- MSIX only upgrades to a higher version, no release without a tag.
- `CHANGELOG.md` in Keep a Changelog format, GitHub Release notes generated on top.

### 9.7 Signing for public releases

A self-signed certificate is fine for the maintainer, but every user would have to import the `.cer` into `TrustedPeople` before installing. Options for public releases, to be decided before 1.0:

| Option | Cost | Notes |
|---|---|---|
| Self-signed + `.cer` in the release | free | Friction for users, SmartScreen warnings. Acceptable for 0.x. |
| [SignPath Foundation](https://signpath.org/) | free for OSS | Application and approval required. PhoneBox uses it. Signing runs in CI with manual approval. |
| Microsoft Store | check current terms | Store signs the package and handles updates. `runFullTrust` needs a justification at submission. |
| Commercial / cloud code signing | paid | Eligibility and price to be checked. |

### 9.8 Installation and updates

- **First install (0.x):** import the `.cer` into `LocalMachine\TrustedPeople` once, then double-click the `.msix` or run `Add-AppxPackage Overtray_1.2.3.0_x64.msix`.
- **Updates in the MVP:** download and install the new `.msix`, settings in `LocalState` are kept.
- **Later, automatic updates:** the release workflow uploads the `.msix` and an `.appinstaller` file to static HTTPS hosting (for example an R2 bucket behind a custom domain). App Installer checks on launch (`OnLaunch`, `HoursBetweenUpdateChecks="24"`). Not needed if the Store route is chosen.

### 9.9 Quality gates

- `TreatWarningsAsErrors` and `Nullable` in `Directory.Build.props`, `.editorconfig` enforced in the build.
- `main` branch protection: `core` and `app` jobs must pass.
- Dependabot weekly: NuGet packages and GitHub Actions versions (also bumps the action major versions shown above).
- Later: a Playwright smoke test for the phone page against a fake event source.

## 10. Risks and open questions

| Risk | Mitigation |
|---|---|
| Notifications that disappear between two polls are missed | The center is read about 0.2 seconds after `NotificationChanged`; only one that comes and goes faster, or within the 1-second gap after a read, is missed. |
| Some apps' notifications never reach the notification center | Probe 1, with at least 3 sources (two apps, one Windows component). |
| `IPolicyConfig` breaks in a Windows update | The audio card shows "unavailable", notifications keep working. |
| The Tailscale VPN drains or gets killed on the phone | The phone is on a charger. The one-hour test covers it. Fallback: own subdomain with Let's Encrypt. |
| Vendor power management (e.g. MIUI) kills the browser | Disable battery optimization for Chrome and Tailscale, document it in `SETUP.md`. The one-hour test covers it. |
| Self-contained package size, roughly 100 MB (estimate) | Acceptable for the MVP. Trimming is not supported with WinForms. |
| Tailscale becomes a hard requirement for users | Document it clearly in the README. The fallback HTTPS path can become an option later. |

## 11. Third-party code

| Source | License | Used for |
|---|---|---|
| [PhoneBox](https://github.com/ersinkoc/phonebox) – `ControlDeck.Native.cs` | MIT | Audio device list and `IPolicyConfig` switching. The adapted file keeps PhoneBox's copyright line and license in its header. |
| PhoneBox – `PushStore.cs`, `NotificationBridge.cs` | MIT | Pattern only (sequence-numbered event queue, 60-second replay limit, no notification text in logs), code rewritten. |
| NAudio | MIT | Core Audio access |
| QRCoder | MIT | Pairing QR code |

[Homedroid](https://github.com/sudiptacmd/homedroid) was reviewed and is not used (different purpose, GPL-3.0).

## 12. Implementation order

1. **Notification-source probe:** minimal MSIX app that lists notifications in a window, compared against the Win+N panel.
2. **Audio-output probe:** the adapted code in a console app, switching while audio plays.
3. **Core:** `EventQueue`, `NotificationDedup`, `BurstLimiter`, `PairingCodes`, `SessionStore` with tests.
4. **App:** WebHost, SSE, phone page, tray menu, pairing.
5. **CI/CD:** `ci.yml` from step 1, `release.yml` with the first installable build.
6. **Acceptance tests** on a Windows 11 PC and an Android phone, then `README.md` and `README.hu.md` with screenshots.
