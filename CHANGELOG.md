# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this
project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.5.0] - 2026-12-31

Far lower CPU use on the PC, and "Clear all on PC" on the phone page.

### Added

- "Clear all on PC" under the notification list removes every listed notification from the
  Windows notification center.
- A thin line under the now playing strip shows how far the track is, for players that report
  it.

### Changed

- Between 21:00 and 07:00 a new notification lights the phone page but no longer vibrates.
- Lower CPU use: the notification center is read when Windows reports a change instead of every
  second, and the app of a notification is looked up only once. New notifications reach the
  phone sooner; changed text in an existing one can take up to 30 seconds.

## [0.4.0] - 2026-12-16

Icons in the top bar, and one scrolling list of the last 30 notifications instead of a
separate history.

### Changed

- The top bar marks CPU, RAM, GPU and network with icons instead of words.
- The notification list keeps the last 30 notifications and scrolls; on a phone on its side
  it fills the left column. The separate history view and its button are gone.

## [0.3.0] - 2026-12-15

Clear notifications on the PC from the phone, now playing with cover art, GPU and network
load, and a tray note when a newer release is out.

### Added

- "Clear on PC" in an app's notification sheet removes its notifications from the Windows
  notification center; the phone shows them as cleared.
- Now playing under the volume dial: the cover, title and artist of what the PC plays, with
  previous, play/pause and next.
- GPU load in the top bar, and on a wide screen (a phone on its side) the network traffic
  down and up.
- The tray menu says when a newer release is out (checked on GitHub once a day) and opens
  its release page.

## [0.2.0] - 2026-12-12

Monitor brightness from the phone, a calmer phone at night, and a simpler audio area.

### Changed

- The audio output list opens from a fourth circle in the PC menu, and a tap on the middle
  of the volume dial mutes; the output and mute buttons under the dial are gone.
- The page behind the open PC menu dims and blurs; the plus circle has no ring.

### Added

- A brightness slider under the volume dial sets all monitors at once, over DDC/CI;
  monitors that do not take it are skipped, and the slider hides when none does.
- Between 21:00 and 07:00 the phone page fades to near black after a minute without a
  touch; a tap or a new notification lights it again.
- `AGENTS.md` (and `CLAUDE.md` pointing to it): notes for coding agents, with English as
  the project language for code, docs, commits and pull requests.

## [0.1.0] - 2026-12-11

The first installable build.

### Added

- Windows notifications on the phone, live over Tailscale: app icons from the Start menu,
  grouping by app (shown as a small pile of cards), a cleared state once a notification
  leaves the Action Center, the full text of an app's notifications on tap, and a history.
  The list scrolls in place when it is longer than its space.
- Volume and mute of the default output, and a switch between outputs, on a dial whose
  ticks move with the music.
- CPU and memory load of the PC in the top bar.
- A PC menu in the middle of the top bar: Show desktop (or bring the windows back), play or
  pause the media, and turn the screens off. Each circle shows what a press will do.
- Pairing with a QR code from the tray menu; the session lasts a year and can be revoked.
- An installable web app with a landscape layout and a screen wake lock.
- The Overtray link as the app icon on the phone and in Windows; the tray icon turns red
  while no phone is connected.
- CI: Core tests on Linux, a JavaScript syntax check, an unsigned MSIX build on Windows.
  Release: a `v*` tag that matches `Directory.Build.props` builds, signs and publishes the
  MSIX with `overtray.cer` and `SHA256SUMS`, with this file's section as the notes.

### Project

- Repository scaffolding: `Overtray.slnx`, `Overtray.Core` and its xUnit tests, the
  `Overtray.App` WinForms shell, shared build properties and `.editorconfig`.
- Documentation: architecture, Core API contract, setup guide, probe templates.
- MSIX manifest template, assets and `packaging/build-msix.ps1` with signed,
  unsigned and `-Dev` modes.
- Developer scripts: self-signed certificate creation and trust, `tailscale serve` setup.
- CI (Core tests on Linux, unsigned MSIX on Windows) and release (signed MSIX,
  `overtray.cer`, `SHA256SUMS`) workflows, issue and pull request templates, Dependabot.
- MIT license, third-party notices, security policy.
