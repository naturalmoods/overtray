# Overtray: notes for coding agents

Overtray is an open-source project. Read `README.md`, `CONTRIBUTING.md` and
`docs/ARCHITECTURE.md` before larger changes.

## Language

English is the project language. Write everything that lands in the repository or on
GitHub in English: code, comments, log messages, UI strings, documentation, commit
messages, branch names, pull requests, review comments, issues and release notes. This
holds even when the maintainer talks to you in another language.

The one exception is `README.hu.md`, a Hungarian translation of `README.md`. When
`README.md` changes in a way a reader would notice, update the translation in the same
pull request.

## Commits and pull requests

- Work on a branch, never commit to `main` directly; `main` changes only through pull
  requests, which are squash-merged.
- Commit subject: one line saying what changed, in plain words
  (`PC menu: page dims and blurs behind the open menu`). The body says why, and what was
  tried and dropped if that matters.
- Fill in `.github/PULL_REQUEST_TEMPLATE.md`. CI has to be green.
- A user-visible change gets a line under `[Unreleased]` in `CHANGELOG.md`.
- Ask the maintainer before pushing, opening or merging a pull request, or tagging.

## Build and test

```sh
dotnet test tests/Overtray.Core.Tests -c Release
dotnet build src/Overtray.App -c Release        # compiles on Linux too
node tools/fake-server.mjs 47811                # the phone page without Windows
```

The fake server serves `src/Overtray.App/wwwroot` with made-up notifications, audio, load
and PC state; open `/pair#testcode` to pair, and `/dev` for the control panel. Use it to
check phone page changes in a browser before they go to a real PC.

## Rules that are easy to break

- The phone page is plain HTML, CSS and JavaScript without a build step. After changing
  `style.css` or `app.js`, bump its `?v=` in `index.html` (and `pair.html` for
  `style.css`), or phones keep the old file.
- Every `/api` endpoint except pairing needs the session cookie; POST endpoints accept
  JSON only, which a cross-site form cannot send.
- The phone never names a program, a path or a command. PC actions are a fixed list
  (`POST /api/pc/{action}`); anything else is a 404.
- No notification text, ts.net hostname, session token or personal data in logs, tests,
  docs, screenshots or commits. Screenshots come from the fake server.
- Never commit a PFX or any secret. The release key lives only in GitHub secrets.
- Releases: see "Releases (maintainers)" in `CONTRIBUTING.md`.
