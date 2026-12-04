// Generates Evalora's brand artwork into Evalora/wwwroot/brand:
//   - the "Aha" mark (a question mark whose dot has become a spark),
//   - wordmarks and full logos (light / dark / mono), favicon.svg,
//   - Curio the mascot in every pose (brand/mascot/curio-<pose>.svg).
//
// All artwork is original and built from the shapes in curio-art.mjs, so the
// mark and every pose share one palette and line weight.
// Run with:  npm install && npm run build
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import opentype from "opentype.js";
import { C, curio, ahaMark } from "./curio-art.mjs";

const here = path.dirname(fileURLToPath(import.meta.url));
const out = path.resolve(here, "../../Evalora/wwwroot/brand");
const mascotOut = path.join(out, "mascot");
fs.mkdirSync(mascotOut, { recursive: true });
const write = (file, svg) => fs.writeFileSync(path.join(out, file), svg.trim() + "\n");

// ---------------------------------------------------------------------------
// The mark. Tight viewBox around the hook and spark (48 x 68 units).
// ---------------------------------------------------------------------------
const markInner = o => ahaMark({ tight: true, ...o }).replace(/^<svg[^>]*>/, "").replace(/<\/svg>$/, "");
const MARK = { w: 48, h: 68, x: 9, y: -2 };
write("evalora-symbol.svg", ahaMark({ tight: true }));
write("evalora-symbol-mono.svg", ahaMark({ tight: true, fg: C.ink, dot: C.ink, ink: C.ink }));
write("favicon.svg", ahaMark({ tight: true, small: true }));

// ---------------------------------------------------------------------------
// Wordmark: "evalora" in Fraunces ExtraBold, converted to outlines so the
// logo never depends on a font being available.
// ---------------------------------------------------------------------------
const font = opentype.parse(fs.readFileSync(path.join(here, "fonts/fraunces-latin-800-normal.woff")).buffer);
const SIZE = 100, TRACK = -2.5;
function wordPath(x, baseline) {
  let d = "", cx = x;
  for (const g of font.stringToGlyphs("evalora")) {
    d += g.getPath(cx, baseline, SIZE).toPathData(2);
    cx += g.advanceWidth * SIZE / font.unitsPerEm + TRACK;
  }
  return { d, width: cx - x - TRACK };
}
const bounds = (() => { const p = font.getPath("evalora", 0, 0, SIZE); return p.getBoundingBox(); })();
const textTop = bounds.y1, textBottom = bounds.y2;          // negative top (ascent), positive descent
const textH = textBottom - textTop;

function wordmark(color) {
  const pad = 2;
  const { d, width } = wordPath(pad, -textTop + pad);
  const w = Math.ceil(width + pad * 2), h = Math.ceil(textH + pad * 2);
  return { svg: `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${w} ${h}" role="img" aria-label="Evalora"><path fill="${color}" d="${d}"/></svg>`, w, h };
}
function logo(textColor, markOpts) {
  // Mark height = 1.25 x the x-height-ish text block; text baseline aligned to the mark's stem.
  const markH = 120, scale = markH / MARK.h, markW = MARK.w * scale;
  const gap = 14, textX = markW + gap;
  const baseline = 98;
  const { d, width } = wordPath(textX, baseline);
  const w = Math.ceil(textX + width + 4), h = markH;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${w} ${h}" role="img" aria-label="Evalora">` +
    `<g transform="scale(${scale.toFixed(4)}) translate(${-MARK.x} ${-MARK.y})">${markInner(markOpts)}</g>` +
    `<path fill="${textColor}" d="${d}"/></svg>`;
}
const wmLight = wordmark(C.ink), wmDark = wordmark("#FBF1E2");
write("evalora-wordmark-light.svg", wmLight.svg);
write("evalora-wordmark-dark.svg", wmDark.svg);
write("evalora-logo-light.svg", logo(C.ink, {}));
write("evalora-logo-dark.svg", logo("#FBF1E2", { ink: "#07061A" }));
write("evalora-logo-mono.svg", logo(C.ink, { fg: C.ink, dot: C.ink, ink: C.ink }));

// ---------------------------------------------------------------------------
// Curio, every pose.
// ---------------------------------------------------------------------------
for (const old of fs.readdirSync(mascotOut)) fs.unlinkSync(path.join(mascotOut, old));
for (const [pose, draw] of Object.entries(curio))
  fs.writeFileSync(path.join(mascotOut, `curio-${pose}.svg`), draw() + "\n");

const logoBox = s => s.match(/viewBox="0 0 (\d+) (\d+)"/).slice(1).map(Number);
console.log("logo light", logoBox(fs.readFileSync(path.join(out, "evalora-logo-light.svg"), "utf8")),
  "wordmark", [wmLight.w, wmLight.h], "poses", Object.keys(curio).join(", "));
