# NoiseTrace design system

This is the single source of truth for how NoiseTrace looks. Every view and custom control uses the tokens
below through theme resources (`{DynamicResource Nt...}`); no hard-coded colours, font sizes or paddings in views.

## 1. Character

A measuring instrument, not a gamer overlay. Quiet graphite surfaces, thin borders, precise numerics, and colour
used only where it carries meaning. The data (spectrum, waterfall, timeline) is the hero; chrome stays out of the way.

Do: 1 px borders, flat panels, tabular numerals, generous alignment grid, dense-but-calm layouts.
Don't: glows/neon, large gradients, drop shadows as decoration, pill-everything, emoji as icons, card mosaics,
more than one accent colour competing in a view.

## 2. Colour tokens

Resource keys are `Nt<Name>Brush` (brush) and `Nt<Name>Color` (colour).

| Token | Dark | Light | Use |
|---|---|---|---|
| `Window` | `#0E1114` | `#F4F5F7` | App background, nav rail |
| `Surface` | `#14181C` | `#FFFFFF` | Panels |
| `SurfaceRaised` | `#1A1F24` | `#F7F8FA` | Hover, inputs, nested blocks |
| `SurfaceSunken` | `#0B0D10` | `#ECEEF1` | Chart plot areas, wells |
| `Control` | `#222930` | `#E7EAED` | Buttons, toggles (rest) |
| `ControlHover` | `#2A323A` | `#DDE1E5` | |
| `ControlPressed` | `#1D2329` | `#D2D7DC` | |
| `Border` | `#262E35` | `#DCE0E4` | Panel and input borders (1 px) |
| `BorderStrong` | `#38424B` | `#BEC6CD` | Focused/hover borders, dividers on raised |
| `GridLine` | `#1E252B` | `#E6E9EC` | Chart grid |
| `TextPrimary` | `#E7EBEE` | `#161A1E` | |
| `TextSecondary` | `#A5AFB8` | `#4A545E` | Labels, descriptions |
| `TextMuted` | `#838E98` | `#626D77` | Axis labels, hints |
| `TextDisabled` | `#48525A` | `#AEB6BD` | |
| `Accent` | `#3FD9C1` | `#09796B` | Brand mint/teal: primary actions, live trace, selection |
| `AccentHover` | `#62E3CF` | `#086A5E` | |
| `AccentPressed` | `#2FB8A3` | `#075A50` | |
| `AccentSubtle` | `#143B37` | `#D8F3EE` | Selected nav item / chip background |
| `OnAccent` | `#06201C` | `#FFFFFF` | Text on accent fills |
| `Violet` | `#9D8CFF` | `#5E4AD4` | Secondary data series, simulated-data marking |
| `VioletSubtle` | `#272447` | `#E7E3FB` | |
| `Attention` | `#F2A65A` | `#9A5A0E` | Things worth attention (orange) |
| `AttentionSubtle` | `#3A2A19` | `#FAEBD9` | |
| `Critical` | `#F0616D` | `#B92C3C` | Reserved for clear, severe problems (clipping, capture failure) |
| `CriticalSubtle` | `#3D1C21` | `#FADDE0` | |
| `Info` | `#5AB0F2` | `#1B6BB3` | Neutral information, links |
| `InfoSubtle` | `#162C3F` | `#DDECF9` | |

Chart series palette (in order): `Accent`, `Violet`, `#F2B35A` amber, `#5AB0F2` sky, `#F27A9B` rose, `#B5D95A` lime,
`#E08CF0` orchid, `#7FD1E8` ice. Light theme uses the same hues darkened ~20 %.

Semantic rules:
- Mint = live signal / primary action / "this is the selection". Violet = second series, and **all simulated data marking**.
- Orange = "notable, look at this". Red only for capture failure, clipping, destructive confirmations.
- Never encode meaning by colour alone: pair with an icon or text.

Spectrogram colour maps (data, not chrome): `magma` (default), `viridis`, `inferno`, `turbo`, `ice` (black-blue-white),
`grayscale`. They are generated at start-up from anchor colours; plot areas stay `SurfaceSunken`.

## 3. Typography

- UI font stack: `Inter` (bundled), then `Segoe UI Variable`, `Segoe UI`, `Microsoft YaHei UI`, `PingFang SC`, sans-serif.
- Numeric read-outs use the same family with tabular figures (`FontFeatures="tnum"`); fall back to `Cascadia Mono`/`Consolas`
  only where a monospace grid is really needed (logs, hex).
- Scale (px / weight): Caption 11/500 (uppercase labels, letter-spacing 0.4), Small 12/400, Body 13/400, BodyStrong 13/600,
  Subtitle 15/600, Title 20/600, Display 28/600 (big live numbers). Line height 1.35 for text blocks.
- Chinese text uses the same sizes; never below 12 px.

## 4. Space, shape, elevation

- Spacing scale: 4, 8, 12, 16, 24, 32. Page padding 24 (16 below 1400 px width). Panel padding 16. Gap between panels 12.
- Radius: 4 for controls, 6 for panels, 999 only for status dots and tiny badges.
- Elevation is expressed with surface steps and 1 px borders. Shadows only for popups/menus/dialogs (one soft shadow).
- Control heights: 28 compact (toolbars), 32 default, 36 primary page actions.
- Icons: 16 px in controls, 20 px in the nav rail, 1.5 px stroke, Lucide outline set (ISC licence) as `StreamGeometry`
  resources named `Icon.<name>`.

## 5. Layout

- Every text has a contrast of at least 4.5 to 1; a test checks all pairs. Window minimum 900 x 560; must be fully usable at 1366 x 768 (content area about 1300 x 700).
- Left nav rail: 208 px with labels, collapses to 56 px (icons + tooltips) automatically under 1280 px or by toggle.
- Top bar (48 px): page title, then right-aligned global status: capture source chip, level mini-meter, record button
  with timer, and the persistent **SIMULATED DATA** badge (violet) whenever any simulated source is active.
- Content pages are built from `Panel` blocks on a 12-column fluid grid; charts stretch, side panels are 280 to 320 px.
- Empty states: icon (32 px, muted), one sentence of what this area shows, one primary action. Error states: what
  happened, why (if known), what the user can do, and a "Details" expander with the technical message.

## 6. Components

Buttons: `Primary` (accent fill, one per view), `Secondary` (control fill), `Ghost` (text only), `Danger` (critical
outline, fill on hover). Toggle buttons use accent text + `AccentSubtle` fill when on.

Status chip: 22 px high, 4 px radius, subtle fill + coloured 6 px dot + text. Variants: neutral, accent, violet,
attention, critical, info.

Read-out tile (hardware tiles): caption label, value in Display or Title with unit in TextSecondary, optional
60-point sparkline. Unavailable values show an em dash and a reason tooltip, never 0.

Chart frame: `SurfaceSunken` plot, `GridLine` grid, axis labels in Caption/TextMuted, cursor read-out in a small
`SurfaceRaised` tag following the pointer; legends are inline labels at the right end of each trace where possible.

Evidence strength: four-step segmented bar (none/weak/moderate/strong) with the word next to it; confidence uses the
same visual with its own wording. No percentages.

## 7. Motion

150 ms ease-out for hover/press/selection; 200 ms for page transitions (opacity only). Charts never animate data
that is not real. Respect low-resource mode by lowering chart frame rate, not by hiding data.

## 8. Brand

Mark: an "N" drawn as a single signal trace ending in a locator ring (`assets/brand/logo-mark.svg`).
Tile `#101418`, trace `Accent` dark value `#3FD9C1`. Wordmark: "NoiseTrace" in Inter 600, "Noise" in TextPrimary
and "Trace" in Accent. Taglines: "Hear the noise. Trace the source." / "听见异响，追踪来源。"
