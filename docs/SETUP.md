# Setup

Overtray has two halves: a small tray app on a Windows 11 PC and a web page on an
Android phone. They talk over [Tailscale](https://tailscale.com/), so the page uses a
real HTTPS certificate and is reachable only from your own tailnet.

- [Users](#users) start at step 1.
- [Maintainers](#maintainer-release-notes) read the last section before tagging a release.
- Developers: [developers](#developers), or `docs/ARCHITECTURE.md` for the design.

## What you need

| | |
|---|---|
| PC | Windows 11 (build 19041 or newer), .NET runtime is bundled in the package |
| Phone | Android 6 or newer with Chrome; the Tailscale app |
| Network | Tailscale on both devices, signed in to the same tailnet |
| Tailscale admin | MagicDNS and HTTPS certificates enabled |
| Disk | about 150 MB on the PC for the self-contained package |

## Users

### 1. Tailscale on the PC

1. Install Tailscale for Windows from https://tailscale.com/download and sign in.
2. Open the [admin console](https://login.tailscale.com/admin/machines) and note the
   machine name. That name becomes part of the URL, `https://<machine>.<tailnet>.ts.net`.
3. Admin console → DNS: turn on **MagicDNS** and **HTTPS Certificates**. Without HTTPS
   certificates `tailscale serve` refuses to issue the ts.net certificate and the phone
   gets a certificate warning.

**Choose a non-descriptive machine name.** Every ts.net certificate is written to public
Certificate Transparency logs, together with the machine name, visible to anyone. `desk`,
`pc-2` or a random word is fine; `peter-home-office` is not. Renaming the machine in the
admin console changes the URL, so the phone has to be paired again.

### 2. `tailscale serve`

The app's web server listens on `127.0.0.1:47800` only. `tailscale serve` terminates
HTTPS in front of it and lets tailnet devices in; nothing else can reach it.

In PowerShell on the PC:

```powershell
.\scripts\tailscale-serve.ps1
```

The script checks that Tailscale is installed and connected, runs
`tailscale serve --bg http://127.0.0.1:47800`, then prints `tailscale serve status`.
Run it from an elevated terminal if Tailscale reports an access error. The equivalent by
hand:

```powershell
tailscale serve --bg http://127.0.0.1:47800
tailscale serve status
```

The status output shows the URL, for example
`https://desk.tail1234.ts.net (tailnet only)`, forwarded to `http://127.0.0.1:47800`.
Open it on the PC first: it should serve the phone page (or a pairing page).

Never use `tailscale funnel`. Funnel publishes the PC's port to the public internet,
which defeats the whole point. `scripts\tailscale-serve.ps1 -Reset` removes the serve
configuration.

### 3. Install the PC app

Download `Overtray_<version>_x64.msix`, `overtray.cer` and `SHA256SUMS` from the releases
page.

1. Verify the download (optional but quick):

   ```powershell
   Get-FileHash .\Overtray_*_x64.msix -Algorithm SHA256
   ```

   Compare it with the matching line in `SHA256SUMS`.

2. Trust the publisher certificate once, in an **administrator** PowerShell:

   ```powershell
   Import-Certificate -FilePath .\overtray.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
   ```

   The GUI route: double-click the `.cer` → **Install Certificate** → **Local Machine** →
   **Place all certificates in the following store** → **Trusted People**.

   This is needed because the release is signed with the project's own certificate, not
   one from a public CA. Only the public key is imported.

3. Install the package: double-click the `.msix`, or

   ```powershell
   Add-AppxPackage .\Overtray_<version>_x64.msix
   ```

4. Overtray starts in the tray. It starts at sign-in by default (an MSIX startup task);
   manage it in **Settings → Apps → Startup**.

If Windows refuses the package with *"This app package is not signed with a trusted
certificate"*, the certificate is not in **TrustedPeople** for the local machine. If it
complains about developer mode, turn on **Settings → System → For developers → Developer
Mode**; signed sideloading is normally allowed without it.

### 4. Grant notification access

Windows only exposes other apps' toasts to a registered listener with explicit consent.

1. Right-click the tray icon → **Notification access** (the item says what the current
   state is).
2. Allow it in the system prompt. If no prompt appears, open
   **Settings → Privacy & security → Notifications** and enable Overtray there.
3. Right-click the tray icon → **Send test notification**. It should appear in the
   Windows notification center and on the phone.

### 5. Pair the phone

1. On the phone: install Tailscale, sign in to the same tailnet, leave it on.
2. The phone has to be on the same tailnet as the PC; mobile data is fine, both go
   through the tailnet.
3. Tray icon → **Pair phone**. A window shows a QR code. The code is valid for two
   minutes and can be used once.
4. Scan the QR code with the phone camera, open the link in Chrome, and confirm pairing.
5. The phone now has a session cookie, valid for a year, and the connection indicator
   says *live*.

Pairing the phone again replaces the previous session. Tray icon → **Revoke pairing**
deletes the session and closes the open stream; the phone has to be paired again.

### 6. Phone settings

The page is a normal web page; it is not an Android app and cannot post Android
notifications. Keep it open:

- **Chrome**: open the page, then menu → **Add to Home screen**. Chrome keeps the page
  alive while it is in the foreground.
- **Tailscale**: keep the VPN on. Turn off battery optimization for it:
  Settings → Apps → Tailscale → Battery → **Unrestricted**.
- **Chrome**: same, Settings → Apps → Chrome → Battery → **Unrestricted**. Otherwise
  Android freezes the page when the screen goes off and notifications stop arriving
  until you open it again.
- **Stay awake while charging**: Settings → About phone → tap **Build number** seven
  times → Developer options → **Stay awake while charging**. The page also requests a
  screen wake lock, but the system setting is the reliable one.
- Screen timeout: two minutes or more, or keep the phone on the charger with the screen
  dimmed.

Vendor Android builds add their own killers:

| Vendor | What to change |
|---|---|
| Xiaomi / Redmi (MIUI, HyperOS) | Security app → Permissions → **Autostart** on for Chrome and Tailscale; Battery → **No restrictions** for both; open recents and lock both apps. |
| Samsung | Settings → Battery → **Background usage limits**: remove Chrome and Tailscale from *Sleeping apps* and turn off *Put unused apps to sleep*. |
| Huawei / Honor | Battery → **App launch**: manage manually, allow auto-launch, secondary launch and running in background for both. |
| OnePlus / Oppo / Realme | Battery → **Battery optimization**: set both apps to *Don't optimize*. |
| Stock Android / Pixel | Settings → Apps → Chrome / Tailscale → Battery → **Unrestricted**. |

The phone is meant to sit on a charger; a one-hour run with the page open is the
acceptance test.

### 7. Turn off PC banners

If the PC should only show notifications on the phone, silence them per app:
**Settings → System → Notifications** → expand the app → turn off **Show notification
banners** and **Play a sound**. Leave **Show in notification center** on. Overtray reads
the notification center, so switching that off also hides the app's notifications from
the phone.

### Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| Page shows *disconnected* | Tailscale off on the phone or the PC; PC asleep | Reconnect Tailscale, wake the PC; the page reconnects by itself |
| `ERR_CONNECTION_REFUSED` on the phone | `tailscale serve` not configured, or Overtray not running | `scripts\tailscale-serve.ps1`, then check the tray icon |
| Certificate warning in Chrome | HTTPS certificates not enabled in the admin console, or serve set up before enabling | Enable it, then `scripts\tailscale-serve.ps1 -Reset` and run it again |
| 404 on the ts.net URL | `tailscale serve` points at a different port | `tailscale serve status`; re-run the script |
| MSIX: `0x800B0109`, untrusted certificate | `.cer` not in `LocalMachine\TrustedPeople` | Step 3, then reinstall |
| MSIX: publisher mismatch | The package was signed with a different certificate than the one you imported | Import the `.cer` from the same release |
| Notifications arrive late or not at all | No listener access, or the app's *notification center* switch is off | Step 4; **Settings → System → Notifications** |
| Audio buttons say unavailable | `IPolicyConfig` is unsupported on this Windows build | Notifications keep working; report the Windows build |
| Phone stops updating after a while | Battery optimization killed Chrome or Tailscale | Step 6 |

Logs are in `%LOCALAPPDATA%\Packages\Overtray_*\LocalState\logs`, kept for seven days.
They contain counts, states and error codes; never notification text.

## Developers

### Requirements

- .NET 10 SDK (the version is pinned in `global.json`), Git.
- Linux or macOS is enough for `Overtray.Core` and its tests.
- Windows 11 is needed to run the app, and the Windows 10/11 SDK for `makeappx.exe` and
  `signtool.exe` (installed with Visual Studio or the standalone SDK installer).
- PowerShell 7 (`pwsh`) is recommended; the scripts also run in Windows PowerShell 5.1.

### Core loop on Linux

```bash
dotnet test tests/Overtray.Core.Tests -c Release
```

Everything in `src/Overtray.Core` is platform independent, nullable-enabled and
warnings-as-errors.

### Compile check of the app on Linux

```bash
dotnet build src/Overtray.App -c Release
```

`EnableWindowsTargeting` is already set in `Overtray.App.csproj`, so the Windows-targeted
project compiles on Linux. It cannot run.

### Windows dev loop

The notification listener needs package identity, so `dotnet run` is not enough for the
app; you install it as an MSIX signed with a local self-signed certificate.

1. Create the dev signing certificate (asks for a PFX password):

   ```powershell
   .\scripts\new-dev-cert.ps1
   ```

   This creates the certificate in `Cert:\CurrentUser\My` and writes `overtray-dev.pfx`
   (private key, git-ignored) and `overtray-dev.cer` to the repository root. Signing uses
   the store copy; the PFX is only needed on another PC.

2. Trust it once, in an **administrator** PowerShell:

   ```powershell
   .\scripts\install-dev-cert.ps1
   ```

3. Configure `tailscale serve` (once per machine, and after a Tailscale reinstall):

   ```powershell
   .\scripts\tailscale-serve.ps1
   ```

4. Build and install a dev package:

   ```powershell
   .\packaging\build-msix.ps1 -Dev
   Add-AppxPackage .\out\Overtray_0.0.0.<build>_x64.msix
   ```

   `-Dev` publishes `src/Overtray.App` in Debug configuration, derives the version from
   the clock (`0.0.0.<build>`, where `<build>` is the number of two-second steps since
   midnight, bumped past any newer dev package already in `out\`), signs with the
   `CN=Overtray Dev` certificate from `Cert:\CurrentUser\My` (no password) and prints the
   `Add-AppxPackage` command. Each build gets a higher version, so `Add-AppxPackage`
   upgrades in place.

   On a PC without that certificate in the store, sign with the PFX instead:

   ```powershell
   .\packaging\build-msix.ps1 -Dev -PfxPath overtray-dev.pfx -PfxPassword 'the-password'
   ```

5. Grant notification access from the tray menu, then pair the phone as described above.

If you re-create the certificate (`new-dev-cert.ps1 -Force`), packages signed with the
old one stop updating; remove the app and install again:

```powershell
Get-AppxPackage Overtray | Remove-AppxPackage
```

Logs are in `%LOCALAPPDATA%\Packages\Overtray_*\LocalState\logs`. `build-msix.ps1 -Dev -Unsigned`
builds a package without signing, useful only to check that packaging works.

### Maintainer release notes

Before the first release:

1. Generate the real signing certificate, keep the PFX off the repository, and commit its
   public part:

   ```powershell
   Export-Certificate -Cert (Get-PfxCertificate .\signing.pfx) -FilePath packaging\overtray.cer
   ```

   `release.yml` fails with a clear message if `packaging/overtray.cer` is missing: the
   release attaches it, and users need it to trust the download. Never commit a PFX.

2. Set the repository secrets and variable used by `release.yml`:
   `SIGNING_PFX_BASE64` (the PFX, base64-encoded), `SIGNING_PFX_PASSWORD`, and the
   variable `MSIX_PUBLISHER` (the certificate subject, for example `CN=Overtray Dev`).

3. Add a `CHANGELOG.md` entry and tag the commit `v<major>.<minor>.<patch>`. The workflow
   runs the Core tests, publishes, signs, writes `SHA256SUMS` and creates the GitHub
   Release with the `.msix`, `overtray.cer` and the checksums.

`ci.yml` builds an unsigned MSIX on every push and pull request; it proves the manifest
and the package are valid, it is not installable.
