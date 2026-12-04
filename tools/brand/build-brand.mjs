// Generates Evalora's brand artwork into Evalora/wwwroot/brand:
//   - the logo symbol, wordmarks and full logos (light/dark/mono),
//   - favicon.svg,
//   - Lora the mascot in every pose (brand/mascot/lora-<pose>.svg).
//
// All artwork is original and built from the shapes below, so every pose
// shares the same proportions and palette. Run with:  npm install && npm run build
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import opentype from "opentype.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const out = path.resolve(here, "../../Evalora/wwwroot/brand");
const mascotOut = path.join(out, "mascot");
fs.mkdirSync(mascotOut, { recursive: true });

// ---------------------------------------------------------------------------
// Palette (mirrors Evalora/wwwroot/css/tokens.css)
// ---------------------------------------------------------------------------
const C = {
    violet: "#6257E8", violetLight: "#8A81F3", violetDeep: "#4A3FCF", violetInk: "#2B2370",
    coral: "#F36F91", amber: "#FFB547", amberDeep: "#E8962A", mint: "#39BFA5", mintLight: "#5FD6BE",
    mintDeep: "#228F7A", blue: "#4779D8", ink: "#252A34", soft: "#F2F4F8", white: "#FFFFFF"
};

const write = (file, svg) => fs.writeFileSync(file, svg.replace(/\n\s*/g, "\n").trim() + "\n");

// ---------------------------------------------------------------------------
// Logo symbol: a rounded tile with a check mark whose tail grows into a leaf.
// Evaluation (the check) + growth (the sprout) = learning that moves forward.
// ---------------------------------------------------------------------------
function symbolBody(id, mono = null) {
    const tile = mono ? `fill="${mono}"` : `fill="url(#${id}-g)"`;
    const mark = mono ? (mono === C.white ? C.ink : C.white) : C.white;
    const leaf = mono ? mark : C.mint;
    const leaf2 = mono ? mark : C.mintLight;
    return `
    ${mono ? "" : `<defs>
      <linearGradient id="${id}-g" x1="6" y1="4" x2="58" y2="62" gradientUnits="userSpaceOnUse">
        <stop offset="0" stop-color="#7A6FF5"/><stop offset=".55" stop-color="${C.violet}"/><stop offset="1" stop-color="#4436C9"/>
      </linearGradient>
      <radialGradient id="${id}-h" cx="18" cy="12" r="30" gradientUnits="userSpaceOnUse">
        <stop offset="0" stop-color="#fff" stop-opacity=".35"/><stop offset="1" stop-color="#fff" stop-opacity="0"/>
      </radialGradient>
    </defs>`}
    <rect width="64" height="64" rx="19" ${tile}/>
    ${mono ? "" : `<rect width="64" height="64" rx="19" fill="url(#${id}-h)"/>
    <circle cx="52" cy="52" r="5" fill="${C.coral}"/>`}
    <path d="M15.5 33.5 L26.5 44 L44 22" fill="none" stroke="${mark}" stroke-width="7.5" stroke-linecap="round" stroke-linejoin="round"/>
    <path d="M44 22 C 44.5 15, 49.5 10.5, 56 10 C 56 17, 51 21.5, 44 22 Z" fill="${leaf}"/>
    <path d="M44 22 C 40 18.5, 39.5 14, 41.5 10.5 C 45 13, 46 17, 44 22 Z" fill="${leaf2}"/>`;
}

const symbol = (id, mono) =>
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="64" height="64" role="img" aria-label="Evalora">${symbolBody(id, mono)}</svg>`;

// Wordmark: "evalora" set in Bricolage Grotesque ExtraBold, converted to
// outlines so the logo never depends on a font being available.
const font = opentype.parse(fs.readFileSync(path.join(here, "fonts/bricolage-grotesque-latin-800-normal.woff")).buffer);
function wordmarkPath(x, baseline, size) {
    const p = font.getPath("evalora", x, baseline, size, { kerning: true, letterSpacing: -0.02 });
    const box = p.getBoundingBox();
    return { d: p.toPathData(2), width: box.x2 - x, box };
}

function wordmark(color, dotColor) {
    const { d, box } = wordmarkPath(0, 40, 48);
    const w = Math.ceil(box.x2 + 2), top = Math.floor(box.y1) - 1, h = Math.ceil(box.y2 - top + 2);
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 ${top} ${w + 10} ${h}" width="${w + 10}" height="${h}" role="img" aria-label="Evalora">
      <path d="${d}" fill="${color}"/>
      <circle cx="${w + 5}" cy="${box.y2 - 4.5}" r="4.5" fill="${dotColor}"/>
    </svg>`;
}

function logo(textColor, id, mono) {
    const { d, box } = wordmarkPath(76, 46, 44);
    const w = Math.ceil(box.x2 + 14);
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${w} 64" width="${w}" height="64" role="img" aria-label="Evalora">
      ${symbolBody(id, mono)}
      <path d="${d}" fill="${textColor}"/>
      <circle cx="${box.x2 + 7}" cy="${box.y2 - 4}" r="4.2" fill="${mono ? textColor : C.coral}"/>
    </svg>`;
}

write(path.join(out, "evalora-symbol.svg"), symbol("s"));
write(path.join(out, "evalora-symbol-mono.svg"), symbol("sm", C.ink));
write(path.join(out, "favicon.svg"), symbol("f"));
write(path.join(out, "evalora-wordmark-light.svg"), wordmark(C.ink, C.coral));
write(path.join(out, "evalora-wordmark-dark.svg"), wordmark(C.white, C.coral));
write(path.join(out, "evalora-logo-light.svg"), logo(C.ink, "ll"));
write(path.join(out, "evalora-logo-dark.svg"), logo(C.white, "ld"));
write(path.join(out, "evalora-logo-mono.svg"), logo(C.ink, "lm", C.ink));

// ---------------------------------------------------------------------------
// Lora, the Evalora mascot: a round seedling. A violet seed body with a mint
// two-leaf sprout, coral cheeks and stubby arms. Every pose below is built
// from the same parts on a 240 x 240 canvas.
// ---------------------------------------------------------------------------
const OUT = C.violetInk;          // outline
const ARM = C.violetDeep;

const defs = `<defs>
  <radialGradient id="body" cx="92" cy="96" r="128" gradientUnits="userSpaceOnUse">
    <stop offset="0" stop-color="#8C84F7"/><stop offset=".45" stop-color="${C.violet}"/><stop offset="1" stop-color="#4234C4"/>
  </radialGradient>
  <linearGradient id="leafA" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="${C.mintLight}"/><stop offset="1" stop-color="${C.mint}"/></linearGradient>
  <linearGradient id="gold" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFD27E"/><stop offset="1" stop-color="${C.amberDeep}"/></linearGradient>
</defs>`;

// Gentle motion lives inside each SVG and switches off for reduced motion.
const style = (extra = "") => `<style>
  .bob{animation:bob 3.2s ease-in-out infinite;transform-origin:120px 210px}
  .sway{animation:sway 4s ease-in-out infinite;transform-origin:121px 64px}
  .blink{animation:blink 5s infinite;transform-box:fill-box;transform-origin:center}
  @keyframes bob{50%{transform:translateY(-4px)}}
  @keyframes sway{50%{transform:rotate(5deg)}}
  @keyframes blink{0%,46%,50%,100%{transform:scaleY(1)}48%{transform:scaleY(.1)}}
  ${extra}
  @media (prefers-reduced-motion: reduce){*{animation:none!important}}
</style>`;

const shadow = `<ellipse cx="120" cy="216" rx="60" ry="8" fill="${C.ink}" opacity=".13"/>`;
const feet = `<g fill="${ARM}" stroke="${OUT}" stroke-width="3.5">
  <ellipse cx="97" cy="206" rx="17" ry="10"/><ellipse cx="143" cy="206" rx="17" ry="10"/></g>`;

const body = `<path d="M120 62 C170 62 196 104 196 146 C196 186 162 208 120 208 C78 208 44 186 44 146 C44 104 70 62 120 62 Z"
  fill="url(#body)" stroke="${OUT}" stroke-width="4"/>
  <ellipse cx="120" cy="170" rx="46" ry="30" fill="#A49DFA" opacity=".35"/>
  <ellipse cx="84" cy="98" rx="17" ry="10" transform="rotate(-32 84 98)" fill="#fff" opacity=".32"/>`;

function sprout(perky = false) {
    const r = perky ? -12 : 0;
    return `<g class="sway"><g transform="rotate(${r} 121 64)">
      <path d="M120 64 C120 54 121 47 122 40" fill="none" stroke="${C.mintDeep}" stroke-width="5" stroke-linecap="round"/>
      <path d="M121 45 C104 26 82 27 75 34 C85 52 106 55 121 45 Z" fill="url(#leafA)" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/>
      <path d="M121 45 C106 39 93 36 82 35" fill="none" stroke="${C.mintDeep}" stroke-width="2" stroke-linecap="round" opacity=".6"/>
      <path d="M122 41 C134 19 158 16 166 23 C158 43 138 48 122 41 Z" fill="url(#leafA)" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/>
      <path d="M122 41 C136 34 148 28 160 25" fill="none" stroke="${C.mintDeep}" stroke-width="2" stroke-linecap="round" opacity=".6"/>
    </g></g>`;
}

function eye(cx, cy, kind, look = [0, 0]) {
    const [dx, dy] = look;
    switch (kind) {
        case "happy":   // ^ ^
            return `<path d="M${cx - 12} ${cy + 3} Q${cx} ${cy - 11} ${cx + 12} ${cy + 3}" fill="none" stroke="${C.ink}" stroke-width="5" stroke-linecap="round"/>`;
        case "calm":    // relaxed, slightly closed
            return `<path d="M${cx - 11} ${cy} Q${cx} ${cy + 8} ${cx + 11} ${cy}" fill="none" stroke="${C.ink}" stroke-width="5" stroke-linecap="round"/>`;
        default:        // open
            return `<g class="blink"><ellipse cx="${cx}" cy="${cy}" rx="13" ry="15.5" fill="#fff" stroke="${OUT}" stroke-width="2.5"/>
              <circle cx="${cx + dx}" cy="${cy + dy + 1}" r="8" fill="${C.ink}"/>
              <circle cx="${cx + dx - 2.8}" cy="${cy + dy - 2.6}" r="2.8" fill="#fff"/></g>`;
    }
}

function face({ eyes = ["open", "open"], look = [0, 0], mouth = "smile", brow = null }) {
    const m = {
        smile: `<path d="M107 154 Q120 166 133 154" fill="none" stroke="${C.ink}" stroke-width="4.5" stroke-linecap="round"/>`,
        open: `<path d="M104 151 Q120 176 136 151 Z" fill="${C.ink}" stroke="${C.ink}" stroke-width="3" stroke-linejoin="round"/>
               <path d="M111 162 Q120 156 129 162 Q120 170 111 162 Z" fill="${C.coral}"/>`,
        o: `<ellipse cx="122" cy="158" rx="6" ry="7" fill="${C.ink}"/>`,
        small: `<path d="M112 156 Q120 161 128 156" fill="none" stroke="${C.ink}" stroke-width="4.5" stroke-linecap="round"/>`,
        grin: `<path d="M104 152 Q120 170 136 152 Z" fill="#fff" stroke="${C.ink}" stroke-width="4" stroke-linejoin="round"/>`
    }[mouth];
    const brows = brow === "raised"
        ? `<path d="M134 100 Q145 92 156 99" fill="none" stroke="${OUT}" stroke-width="4" stroke-linecap="round"/>
           <path d="M85 106 Q96 102 107 106" fill="none" stroke="${OUT}" stroke-width="4" stroke-linecap="round"/>`
        : "";
    return `${brows}${eye(96, 128, eyes[0], look)}${eye(144, 128, eyes[1], look)}
      <ellipse cx="76" cy="152" rx="11" ry="6.5" fill="${C.coral}" opacity=".7"/>
      <ellipse cx="164" cy="152" rx="11" ry="6.5" fill="${C.coral}" opacity=".7"/>${m}`;
}

// An arm is a thick rounded stroke with an outline: shoulder -> (control) -> hand.
function arm(d, cls = "") {
    return `<g class="${cls}" fill="none" stroke-linecap="round" stroke-linejoin="round">
      <path d="${d}" stroke="${OUT}" stroke-width="21"/><path d="${d}" stroke="${ARM}" stroke-width="14"/></g>`;
}

const ARMS = {
    restL: "M58 150 Q44 164 46 180",
    restR: "M182 150 Q196 164 194 180",
    waveR: "M184 142 Q206 124 210 98",
    upL: "M56 140 Q36 118 32 92",
    upR: "M184 140 Q204 118 208 92",
    chinR: "M186 152 Q178 184 150 176",
    holdL: "M60 156 Q70 184 98 182",
    holdR: "M180 156 Q170 184 142 182",
    raiseR: "M184 146 Q204 130 206 108",
    pointR: "M184 150 Q206 146 220 132"
};

// ----- Props -----------------------------------------------------------------
const sparkle = (x, y, s = 1, color = C.amber, cls = "") =>
    `<path class="${cls}" transform="translate(${x} ${y}) scale(${s})" d="M0 -12 C2 -3 3 -2 12 0 C3 2 2 3 0 12 C-2 3 -3 2 -12 0 C-3 -2 -2 -3 0 -12 Z" fill="${color}" stroke="${OUT}" stroke-width="2" stroke-linejoin="round"/>`;

const confetti = `<g class="confetti">
  <rect x="28" y="40" width="10" height="16" rx="3" fill="${C.coral}" transform="rotate(-24 33 48)"/>
  <rect x="196" y="36" width="10" height="16" rx="3" fill="${C.mint}" transform="rotate(28 201 44)"/>
  <circle cx="58" cy="22" r="6" fill="${C.amber}"/><circle cx="182" cy="16" r="5" fill="${C.blue}"/>
  <rect x="14" y="112" width="9" height="14" rx="3" fill="${C.amber}" transform="rotate(40 18 119)"/>
  <rect x="214" y="122" width="9" height="14" rx="3" fill="${C.coral}" transform="rotate(-36 218 129)"/>
  <circle cx="222" cy="72" r="5" fill="${C.violetLight}"/><circle cx="20" cy="76" r="4.5" fill="${C.mint}"/>
</g>`;

const checkBadge = (x, y, r = 26) => `<g transform="translate(${x} ${y})">
  <circle r="${r}" fill="${C.mint}" stroke="${OUT}" stroke-width="4"/>
  <path d="M${-r * .42} 0 L${-r * .1} ${r * .32} L${r * .45} ${-r * .3}" fill="none" stroke="#fff" stroke-width="${r * .26}" stroke-linecap="round" stroke-linejoin="round"/></g>`;

const trophy = `<g transform="translate(120 176)">
  <path d="M-22 -30 H22 V-12 C22 4 12 14 0 14 C-12 14 -22 4 -22 -12 Z" fill="url(#gold)" stroke="${OUT}" stroke-width="4" stroke-linejoin="round"/>
  <path d="M-22 -24 C-36 -24 -36 -4 -18 -2 M22 -24 C36 -24 36 -4 18 -2" fill="none" stroke="${OUT}" stroke-width="4" stroke-linecap="round"/>
  <rect x="-6" y="13" width="12" height="10" fill="${C.amberDeep}" stroke="${OUT}" stroke-width="3.5"/>
  <rect x="-17" y="22" width="34" height="9" rx="3" fill="${C.violetDeep}" stroke="${OUT}" stroke-width="3.5"/>
  ${sparkle(0, -14, .55, "#fff")}</g>`;

const clipboard = `<g transform="translate(120 178) rotate(-6)">
  <rect x="-32" y="-26" width="64" height="52" rx="8" fill="#fff" stroke="${OUT}" stroke-width="4"/>
  <rect x="-12" y="-32" width="24" height="12" rx="4" fill="${C.amber}" stroke="${OUT}" stroke-width="3.5"/>
  <path d="M-20 -6 H14 M-20 6 H20 M-20 17 H4" stroke="#C9C5F2" stroke-width="4" stroke-linecap="round"/>
  <path d="M10 13 L15 18 L24 6" fill="none" stroke="${C.mint}" stroke-width="4" stroke-linecap="round" stroke-linejoin="round"/></g>`;

const pencil = (x, y, rot) => `<g transform="translate(${x} ${y}) rotate(${rot})">
  <rect x="-6" y="-34" width="12" height="44" rx="2" fill="${C.amber}" stroke="${OUT}" stroke-width="3.2"/>
  <rect x="-6" y="-40" width="12" height="9" rx="3" fill="${C.coral}" stroke="${OUT}" stroke-width="3.2"/>
  <path d="M-6 10 L0 24 L6 10 Z" fill="#F7D9B3" stroke="${OUT}" stroke-width="3.2" stroke-linejoin="round"/>
  <path d="M-2 19 L0 24 L2 19 Z" fill="${C.ink}"/></g>`;

const hourglass = `<g transform="translate(120 178)">
  <rect x="-22" y="-34" width="44" height="8" rx="4" fill="${C.blue}" stroke="${OUT}" stroke-width="3.5"/>
  <rect x="-22" y="26" width="44" height="8" rx="4" fill="${C.blue}" stroke="${OUT}" stroke-width="3.5"/>
  <path d="M-16 -26 C-16 -6 -4 -4 -4 0 C-4 4 -16 6 -16 26 H16 C16 6 4 4 4 0 C4 -4 16 -6 16 -26 Z" fill="#EAF2FF" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/>
  <path class="sand-top" d="M-10 -18 H10 C8 -10 2 -6 0 -3 C-2 -6 -8 -10 -10 -18 Z" fill="${C.amber}"/>
  <path class="sand-bot" d="M-12 24 C-10 14 -4 12 0 10 C4 12 10 14 12 24 Z" fill="${C.amber}"/></g>`;

const magnifier = `<g transform="translate(196 104) rotate(-20)">
  <rect x="-5" y="18" width="10" height="34" rx="5" fill="${C.violetDeep}" stroke="${OUT}" stroke-width="3.5"/>
  <circle r="22" fill="#EAF2FF" fill-opacity=".75" stroke="${OUT}" stroke-width="4"/>
  <circle r="22" fill="none" stroke="${C.blue}" stroke-width="5" stroke-opacity=".8"/>
  <path d="M-10 -8 Q-6 -14 2 -14" fill="none" stroke="#fff" stroke-width="4" stroke-linecap="round"/></g>`;

const emptyBox = `<g transform="translate(58 182)">
  <path d="M-34 -8 L0 -20 L34 -8 L34 22 L0 34 L-34 22 Z" fill="#FFE1A6" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/>
  <path d="M-34 -8 L0 4 L34 -8 M0 4 V34" fill="none" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/>
  <path d="M-34 -8 L-46 -24 L-12 -36 L0 -20 Z" fill="#FFD27E" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/>
  <path d="M34 -8 L46 -24 L12 -36 L0 -20 Z" fill="#FFD27E" stroke="${OUT}" stroke-width="3.5" stroke-linejoin="round"/></g>`;

const thought = `<g class="think">
  <circle cx="186" cy="74" r="5" fill="#fff" stroke="${OUT}" stroke-width="3"/>
  <circle cx="198" cy="56" r="8" fill="#fff" stroke="${OUT}" stroke-width="3"/>
  <rect x="186" y="10" width="46" height="36" rx="18" fill="#fff" stroke="${OUT}" stroke-width="3.5"/>
  <path d="M203 22 Q203 16 209 16 Q215 16 215 22 Q215 26 209 28 V31" fill="none" stroke="${C.violet}" stroke-width="4" stroke-linecap="round"/>
  <circle cx="209" cy="38" r="2.6" fill="${C.violet}"/></g>`;

const heart = (x, y, s = 1) => `<path transform="translate(${x} ${y}) scale(${s})" d="M0 8 C-14 -2 -12 -14 -4 -14 C-1 -14 0 -11 0 -10 C0 -11 1 -14 4 -14 C12 -14 14 -2 0 8 Z" fill="${C.coral}" stroke="${OUT}" stroke-width="2.5" stroke-linejoin="round"/>`;

const waveLines = `<g class="wave-lines" fill="none" stroke="${C.amber}" stroke-width="4" stroke-linecap="round">
  <path d="M219 84 Q225 92 223 102"/><path d="M227 74 Q235 87 232 102"/></g>`;

const medal = `<g transform="translate(120 182)">
  <path d="M-16 -36 L-6 -8 M16 -36 L6 -8" stroke="${C.coral}" stroke-width="10" stroke-linecap="round"/>
  <circle r="20" fill="url(#gold)" stroke="${OUT}" stroke-width="4"/>
  ${sparkle(0, 0, .75, "#fff")}</g>`;

// ----- Poses -----------------------------------------------------------------
// back: drawn behind the body; front: drawn over the body.
const poses = {
    welcome: {
        title: "Lora waving hello",
        back: [arm(ARMS.restL)], front: [arm(ARMS.waveR, "wave"), waveLines],
        face: { mouth: "open" },
        css: ".wave{animation:wave 1.8s ease-in-out infinite;transform-origin:184px 142px}@keyframes wave{0%,60%,100%{transform:rotate(0)}15%,45%{transform:rotate(-14deg)}30%{transform:rotate(8deg)}}"
    },
    thinking: {
        title: "Lora thinking",
        back: [arm(ARMS.restL)], front: [arm(ARMS.chinR), thought],
        face: { look: [-3, -5], mouth: "o", brow: "raised" },
        css: ".think{animation:think 2.6s ease-in-out infinite}@keyframes think{50%{transform:translateY(-3px)}}"
    },
    celebrating: {
        title: "Lora celebrating",
        perky: true,
        back: [confetti, arm(ARMS.upL, "cheer-l"), arm(ARMS.upR, "cheer-r")], front: [sparkle(30, 86, .9), sparkle(214, 84, .9)],
        face: { eyes: ["happy", "happy"], mouth: "open" },
        css: ".confetti{animation:pop 2.4s ease-in-out infinite}@keyframes pop{50%{transform:translateY(-6px)}}.cheer-l{animation:cl 1.2s ease-in-out infinite;transform-origin:56px 140px}.cheer-r{animation:cr 1.2s ease-in-out infinite;transform-origin:184px 140px}@keyframes cl{50%{transform:rotate(-8deg)}}@keyframes cr{50%{transform:rotate(8deg)}}"
    },
    encouraging: {
        title: "Lora cheering you on",
        back: [arm(ARMS.restL)], front: [arm(ARMS.raiseR), heart(206, 92, 1.1), sparkle(186, 70, .6)],
        face: { eyes: ["open", "happy"], mouth: "grin" },
        css: ""
    },
    working: {
        title: "Lora working on a checklist",
        back: [], front: [arm(ARMS.holdL), clipboard, arm(ARMS.holdR), pencil(150, 168, 30)],
        face: { look: [0, 5], mouth: "small" },
        css: ""
    },
    waiting: {
        title: "Lora waiting patiently",
        back: [], front: [arm(ARMS.holdL), arm(ARMS.holdR), hourglass],
        face: { eyes: ["calm", "calm"], mouth: "smile" },
        css: ".sand-top{animation:st 3s linear infinite;transform-box:fill-box;transform-origin:bottom}.sand-bot{animation:sb 3s linear infinite;transform-box:fill-box;transform-origin:bottom}@keyframes st{to{transform:scaleY(.3)}}@keyframes sb{from{transform:scaleY(.4)}}"
    },
    success: {
        title: "Lora with a check mark",
        back: [arm(ARMS.restL)], front: [arm(ARMS.raiseR), checkBadge(206, 92, 24), sparkle(178, 62, .55), sparkle(232, 128, .5, C.mint)],
        face: { eyes: ["happy", "happy"], mouth: "smile" },
        css: ""
    },
    empty: {
        title: "Lora looking for something",
        back: [emptyBox], front: [arm(ARMS.restL), arm(ARMS.raiseR), magnifier],
        face: { look: [5, -2], mouth: "o" },
        css: ""
    },
    complete: {
        title: "Lora with a medal for finishing",
        perky: true,
        back: [confetti], front: [arm(ARMS.holdL), arm(ARMS.holdR), medal],
        face: { eyes: ["happy", "happy"], mouth: "open" },
        css: ".confetti{animation:pop 2.4s ease-in-out infinite}@keyframes pop{50%{transform:translateY(-6px)}}"
    },
    trophy: {
        title: "Lora holding a trophy",
        perky: true,
        back: [], front: [arm(ARMS.holdL), arm(ARMS.holdR), trophy, sparkle(52, 82, .7), sparkle(190, 66, .6, C.coral)],
        face: { eyes: ["happy", "happy"], mouth: "grin" },
        css: ""
    }
};

for (const [name, p] of Object.entries(poses)) {
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 240" width="240" height="240" role="img" aria-label="${p.title}">
      ${defs}${style(p.css)}
      ${shadow}
      <g class="bob">
        ${p.back.join("")}
        ${feet}${body}${sprout(p.perky)}${face(p.face)}
        ${p.front.join("")}
      </g></svg>`;
    write(path.join(mascotOut, `lora-${name}.svg`), svg);
}

console.log(`Wrote logo files and ${Object.keys(poses).length} mascot poses to ${path.relative(process.cwd(), out)}`);
