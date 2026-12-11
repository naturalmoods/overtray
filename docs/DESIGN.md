# Design

The phone page's look: colours, icons and the decisions still open.

## Palette: Lime on graphite

All colours are CSS variables in `src/Overtray.App/wwwroot/style.css` (`:root`).

| Role | Variable | Value |
|---|---|---|
| Background | `--bg` / `--bg-deep` | `#0a0b0a` / `#121411` |
| Card | `--surface-solid` | `#171a16` |
| Text | `--text` / `--muted` / `--faint` | `#f1f5ea` / `#9aa391` / `#5c6356` |
| Accent | `--accent` / `--accent-2` / `--accent-solid` | `#c6f432` / `#dcfa8a` / `#84cc16` |
| Connected | `--good` | `#c6f432` (same as the accent) |
| Connecting | `--warn` | `#f5a524` |
| Lost / error | `--bad` | `#f2634f` |

Accent glows run at about 70% of the old blue's strength, so the lime does not glare.

`app.js` reads its colours from these variables too: the dial tick gradient
(`--accent-solid` to `--accent-2`) and the link icon's turn from `--warn` to `--good`. Keep
these six-digit hex values, because `app.js` parses them.

## Icons: Phosphor Regular

- All icons except the connection link: history, output chevron, audio output, mute, muted.
- Inlined as SVG paths with `class="ph"` (Phosphor draws them as filled shapes, not strokes).

## Open: the link icon

The connection link keeps its own hand-drawn shape for now, because its animation moves
four separate parts (`link-left`, `link-right`, `link-bar`, `link-spark`).

Chosen for later: **Lucide `link-2`** (the horizontal link). It is already built like ours,
a left half, a right half and a bar, so each piece maps straight onto `link-left`,
`link-right` and `link-bar`; keep `link-spark` as it is. Lucide paths:

```text
link-left:  M9 17H7A5 5 0 0 1 7 7h2
link-right: M15 7h2a5 5 0 1 1 0 10h-2
link-bar:   M8 12h8
```

Lucide is drawn at a 2px stroke, the Phosphor icons read at about 1.5px: set the link's
stroke to about 1.6-1.8 so it sits with them. Check the half-gap (2.5px idle) and the
pull-back distance frame by frame after the swap. Lucide is ISC licensed: add it to
`THIRD-PARTY-NOTICES.md` when the link is swapped.
