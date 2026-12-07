# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this
project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Repository scaffolding: `Overtray.slnx`, `Overtray.Core` and its xUnit tests, the
  `Overtray.App` WinForms shell, shared build properties and `.editorconfig`.
- Documentation: architecture, Core API contract, setup guide, probe templates.
- MSIX manifest template, placeholder assets and `packaging/build-msix.ps1` with signed,
  unsigned and `-Dev` modes.
- Developer scripts: self-signed certificate creation and trust, `tailscale serve` setup.
- CI (Core tests on Linux, unsigned MSIX on Windows) and release (signed MSIX,
  `overtray.cer`, `SHA256SUMS`) workflows, issue and pull request templates, Dependabot.
- MIT license, third-party notices, security policy.

### Notes

- Nothing has been released yet; the first installable build will be tagged `v0.1.0`.
- The notification watcher, pairing, web host and phone page are not implemented yet.
