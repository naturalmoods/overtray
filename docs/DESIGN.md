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

Colours also set in `app.js`: the dial tick gradient (`TICK_FROM` / `TICK_TO`) and the
link icon's amber-to-lime turn when it connects.

## Icons: Phosphor, Regular + Fill

- Regular (quiet): history, output chevron.
- Fill (things you tap): audio output, mute, muted.
- Inlined as SVG paths with `class="ph"` (filled shapes, not strokes).

## Open: the link icon

The connection link keeps its own hand-drawn shape for now, because its animation moves
four separate parts (`link-left`, `link-right`, `link-bar`, `link-spark`).

Chosen for later: redraw it in **Phosphor Regular** style (`link-simple-horizontal`:
two rounded halves and a bar), keeping the same four parts and class names so the
animation code stays as it is. Check the half-gap (2.5px idle) and pull-back distance
frame by frame after the redraw. Do not use a filled link: the bar could not draw across.
