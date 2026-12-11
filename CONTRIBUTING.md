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
| `docs` | Architecture, design, Core API contract, setup, screenshots. |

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

Set up once (done): `packaging/overtray.cer` is the public half of the signing key, the
same `CN=Overtray Dev` certificate the dev packages use, so a release installs over a dev
build as an update. The repository holds the private half as the secrets
`SIGNING_PFX_BASE64` and `SIGNING_PFX_PASSWORD`, and its subject as the variable
`MSIX_PUBLISHER`. Never commit the PFX.

For each release:

1. Set `<Version>` in `Directory.Build.props` to the new SemVer version.
2. Move the `[Unreleased]` entries in `CHANGELOG.md` under `## [<version>] - <date>`; that
   section becomes the release notes.
3. Merge to `main`, then tag the merge commit and push the tag:
   `git tag v<version> && git push origin v<version>`.
4. `release.yml` checks that the tag matches `Directory.Build.props`, tests, publishes,
   signs, writes `SHA256SUMS` and creates the GitHub Release with the MSIX, `overtray.cer`
   and the checksums. MSIX only installs a higher version over a lower one.
