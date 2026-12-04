# Evalora brand: "Learning meets play"

Evalora should feel playful, friendly and energetic while staying premium and
professional. It must not look like a university portal, a generic admin
template, or a children's game. This document records the creative direction,
the mascot exploration and the decisions taken.

All artwork is original and stored locally in `Evalora/wwwroot/brand`. It is
generated from source by `tools/brand/build-brand.mjs` (`npm install && npm run build`),
so every logo and mascot pose shares the same shapes and palette.

## Personality

| Evalora is | Evalora is not |
|---|---|
| Encouraging, warm, clear | Childish, noisy, gamified for its own sake |
| Confident and precise with data | Corporate grey, table-only |
| Colourful with a single dominant brand colour | A rainbow on every element |

## Colour

One brand colour (violet) carries identity and every primary action. Four
accents add energy but are used sparingly: illustration, charts, status and
small highlights. Text never relies on an accent alone.

| Role | Light | Dark | Use |
|---|---|---|---|
| Violet (brand) | `#6257E8` | `#9D95FF` | Primary buttons, links, focus, active navigation |
| Coral | `#F36F91` | `#FF8FAB` | Highlights, celebration, the logo dot |
| Amber | `#FFB547` | `#FFC266` | Warnings, timers running low, active-nav marker |
| Mint | `#39BFA5` | `#4FD1B1` | Success, growth, the sprout |
| Blue | `#4779D8` | `#82A9F2` | Information, secondary chart series |
| Charcoal | `#252A34` | `#EEEDF7` | Text |
| Soft neutral | `#F5F4FB` | `#12101F` | Page background (violet-tinted) |

Semantic text colours are darker or lighter variants that meet WCAG AA; see
`docs/DESIGN-SYSTEM.md` for the contrast table.

## Typography

- **Bricolage Grotesque** (ExtraBold/Bold) for headings and large numbers:
  expressive, slightly quirky letterforms that feel modern and friendly.
- **Figtree** (400–700) for everything else: geometric, open and very legible
  at small sizes and in forms.

Both are open-source (SIL OFL 1.1) and self-hosted from `wwwroot/fonts`.

## Logo

The symbol is a rounded violet tile with a white check mark whose tail grows
into a mint leaf, plus a coral dot. Evaluation (the check) and growth (the
sprout) together: learning that moves forward. The wordmark is "evalora" in
lowercase Bricolage Grotesque, converted to outlines, ending in the coral dot.

Files: `evalora-symbol.svg`, `evalora-logo-light.svg` (on light backgrounds),
`evalora-logo-dark.svg` (on dark backgrounds), `evalora-logo-mono.svg`,
`evalora-wordmark-*.svg`, `favicon.svg`, `favicon.ico`, PNG app icons.

## Mascot exploration

Three original concepts were explored. Each had to be simple enough to draw
consistently in many poses, readable at 96 px, and connected to the brand
idea rather than to an existing product's mascot.

### 1. Lora the Seedling (selected)

- **Appearance:** a round violet seed with a two-leaf mint sprout on top, big
  friendly eyes, coral cheeks, stubby arms and feet.
- **Personality:** curious, patient and quietly proud of you. Cheers loudly
  when you finish, waits calmly while you work.
- **Shape:** one soft egg-shaped body (about 1 : 0.95), no neck, so every pose
  reads from the silhouette alone. The sprout gives a recognisable top.
- **Colours:** brand violet body with a soft highlight, mint leaves, coral
  cheeks; amber and blue only in props.
- **Brand link:** the sprout is the same leaf as the logo; seeds grow, and so
  do learners. The name echoes "Eva*lora*".

### 2. Pip the Paper Plane

- **Appearance:** a folded paper plane with a face on the nose, coral wing
  stripes and an amber trail.
- **Personality:** quick, upbeat, always "ready for take-off".
- **Shape:** angular triangle; very distinctive in motion.
- **Colours:** white paper with violet folds, coral stripe, amber trail.
- **Brand link:** submitting answers is "sending" them.
- **Why not chosen:** hard to give arms and expressions without breaking the
  paper metaphor; reads poorly at small sizes; feels about speed, not learning.

### 3. Orbi the Comet

- **Appearance:** a round glowing star body with an amber tail and a tiny
  ring orbiting it.
- **Personality:** bright, ambitious, a little cheeky.
- **Shape:** circle plus a long tail, so poses would rely on the tail.
- **Colours:** amber body, coral tail, violet ring.
- **Brand link:** "aim high", progress as a journey.
- **Why not chosen:** the glow and tail are busy next to dense data, amber
  body has weak contrast on light backgrounds, and it competes with the timer
  and warning colours used in the exam.

## Lora's poses

Every pose is in `wwwroot/brand/mascot/lora-<pose>.svg` and is placed with the
`<mascot pose="…" size="sm|md|lg|xl" />` tag helper. Each SVG has gentle
built-in motion (a slow bob, swaying leaves, a blink) that switches off when
the visitor prefers reduced motion.

| Pose | Used for |
|---|---|
| `welcome` | Sign-in panel, landing page, student start page |
| `thinking` | Error pages, "not found", closed links |
| `celebrating` | Reserved for celebrations (confetti, both arms up) |
| `encouraging` | Exam review step ("you're nearly there") |
| `working` | Admin and teacher dashboards |
| `waiting` | Access denied / waiting states |
| `success` | Successful confirmations |
| `empty` | Empty lists and search results |
| `complete` | Assessment completion page |
| `trophy` | Reserved for achievements |

### Where Lora does not appear

Lora supports the experience and never competes with a task. She is not shown
on dense data tables, inside forms, beside individual exam questions, or more
than once per screen. All placements are decorative (`alt=""`): every message
she accompanies is also written in text.
