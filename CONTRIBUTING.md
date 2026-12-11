# Contributing

Thanks for taking a look. Overtray is a small project with a deliberately small scope: the
MVP list and the out-of-scope list in `docs/ARCHITECTURE.md` are the contract. If a change
adds a component, a dependency or a configuration knob, say why in the pull request.

## Before you start

- Open an issue for anything larger than a typo or a one-line fix, so nobody writes the
  same patch twice.
- Security problems do not go to the issue tracker: see `SECURITY.md`.

## Layout

| Path | Contents |
|---|---|
| `src/Overtray.Core` | Platform-independent logic: event queue, de-duplication, burst limit, pairing, sessions. Builds and tests anywhere. |
| `src/Overtray.App` | Windows-only layer: tray, notification listener, audio, Kestrel, phone assets in `wwwroot`. |
| `tests/Overtray.Core.Tests` | xUnit tests for Core. |
| `packaging` | MSIX manifest template, assets, `build-msix.ps1`. |
| `scripts` | Developer and setup helpers (Windows PowerShell). |
| `docs` | Architecture, Core API contract, setup, probe results. |

## Development

Requirements, the Linux loop and the Windows dev loop (dev certificate, `build-msix.ps1
-Dev`, `Add-AppxPackage`) are in `docs/SETUP.md#developers`.

```bash
dotnet test tests/Overtray.Core.Tests -c Release
dotnet build Overtray.slnx -c Release            # Windows
dotnet build src/Overtray.App -c Release         # compile check on Linux too
```

Please run the tests before opening a pull request. CI runs the same commands.

The phone page can be worked on without Windows: `node tools/fake-server.mjs` serves
`wwwroot` with a fake API on `http://127.0.0.1:47801`. Open `/pair#testcode` to pair, and
`/dev` for buttons that send notifications or close them on the PC, drop the connection for a few seconds (to see the
connect animation) or toggle audio.

## Rules

- `Overtray.Core` stays platform independent; anything that touches Windows APIs belongs
  in `Overtray.App`.
- Changing a public signature in Core means updating `docs/CORE-API.md` and the tests.
- Never log or store notification text, ts.net hostnames, session tokens or pairing codes.
  Counts, states and error codes only.
- Adapted third-party code keeps its upstream copyright and license header; a new
  dependency needs a reason in the pull request and an entry in `THIRD-PARTY-NOTICES.md`.
- Warnings are errors and nullable is on. Fix the warning, do not suppress it.
- Match the surrounding code style; `.editorconfig` is enforced by the build.

## Pull requests

Keep them focused. A user-visible change gets a line under `[Unreleased]` in
`CHANGELOG.md`. The pull request template has the checklist; CI has to be green.

## Releases (maintainers)

1. Before the first release, commit `packaging/overtray.cer`: the public certificate that
   matches the signing key. `release.yml` fails with a clear message without it, because
   the release attaches it and users import it into `TrustedPeople` to install the
   package. Never commit the PFX.
2. Set the repository secrets and variable used by `release.yml`: `SIGNING_PFX_BASE64`,
   `SIGNING_PFX_PASSWORD` (secrets) and `MSIX_PUBLISHER` (variable, the certificate
   subject, for example `CN=Overtray Dev`).
3. Move the `[Unreleased]` entries in `CHANGELOG.md` under the new version, then tag the
   release commit `v<major>.<minor>.<patch>`. Versions are SemVer, and the tag becomes the
   MSIX version `major.minor.patch.0`.
4. The workflow tests, publishes, signs, writes `SHA256SUMS` and creates the GitHub
   Release. Installer updates only move forward: MSIX accepts a higher version only.
