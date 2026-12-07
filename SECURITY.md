# Security policy

## Supported versions

Overtray is pre-1.0. Only the latest release gets fixes.

| Version | Supported |
|---|---|
| 0.x (latest) | yes |
| older 0.x | no |

## Reporting a vulnerability

Use GitHub's private vulnerability reporting on this repository: **Security** tab →
**Report a vulnerability**. That opens a private advisory visible only to the maintainers.

Please do not open a public issue for a security problem. Include:

- the Overtray version and the Windows build,
- what you did and what happened, with the impact you see,
- a minimal reproduction if you have one.

Remove notification contents, your ts.net hostname and session cookies from anything you
attach.

This is a hobby project without a bounty. Expect an acknowledgement within about seven
days, and a fix or a written explanation as soon as the issue is understood. Credit in
the release notes if you want it.

## Scope

In scope:

- Authentication and session handling: pairing, cookie validation, revocation, a
  notification listener endpoint reachable without a session.
- Exposure beyond the tailnet, including any path that makes the PC reachable from the
  public internet.
- Leaks of notification data: to disk, logs, the release artifacts, or to devices that are
  not paired.
- Path traversal or similar in the static file server and the API.
- Supply chain: the release workflow, the signing key handling, the update path.

Out of scope:

- Anything that requires administrator rights, code execution on the PC before Overtray
  starts, or physical access to an unlocked machine.
- Bugs in Windows, Tailscale, Chrome or Android.
- Denial of service by flooding the PC with notifications, or by keeping the phone page
  closed.
- Someone reading the screen of the paired phone.

## Design notes

- Kestrel listens on `127.0.0.1` only. Requests arrive through `tailscale serve`, so
  "the connection comes from localhost" is never treated as authentication; every endpoint
  except pairing and the health check requires the session cookie.
- `tailscale funnel` is never used. The tailnet is the network boundary.
- Pairing codes are single-use, valid for two minutes and rate limited; sessions are 32
  random bytes in an `HttpOnly`, `Secure`, `SameSite=Strict` cookie. Only hashes are
  stored, DPAPI-protected, and a revoke invalidates the live stream.
- Notifications are kept in memory only: the last five, nothing older than sixty seconds
  is replayed. Logs never contain notification text.
- The release signing key exists only in GitHub secrets and on the maintainer's machine.
  The repository holds the public `.cer` so users can verify the package.
