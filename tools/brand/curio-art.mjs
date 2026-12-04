// Curio, the Evalora mascot, and the "Aha" logo mark. Original artwork drawn
// from code so every pose shares the same shapes, line weights and palette.
export const C = {
  ink: '#1D1B36', paper: '#FBF5EA', ember: '#FF5B37', emberD: '#D93A18',
  sun: '#FFC83D', mint: '#2BC4A0', mintD: '#17977B', cobalt: '#3D5AFE',
  lilac: '#B7A6FF', pink: '#FF9EC2', cream: '#FFF1DC', white: '#FFFFFF'
};

const eye = (x, y, o = {}) => {
  const r = o.r ?? 8, look = o.look ?? [1, 0];
  if (o.closed) return `<path d="M${x - r} ${y + 1} Q${x} ${y - r} ${x + r} ${y + 1}" fill="none" stroke="${C.ink}" stroke-width="4.5" stroke-linecap="round"/>`;
  if (o.happy) return `<path d="M${x - r} ${y + 2} Q${x} ${y - r - 2} ${x + r} ${y + 2}" fill="none" stroke="${C.ink}" stroke-width="5" stroke-linecap="round"/>`;
  if (o.swirl) return `<circle cx="${x}" cy="${y}" r="${r + 1}" fill="#fff" stroke="${C.ink}" stroke-width="3.5"/><path d="M${x} ${y} m-4 0 a4 4 0 1 1 4 4 a2 2 0 1 1 -2 -2" fill="none" stroke="${C.ink}" stroke-width="2.6" stroke-linecap="round"/>`;
  return `<ellipse cx="${x}" cy="${y}" rx="${r}" ry="${r * 1.12}" fill="#fff" stroke="${C.ink}" stroke-width="3.5"/>` +
    `<circle cx="${x + look[0] * r * 0.35}" cy="${y + look[1] * r * 0.35}" r="${r * 0.55}" fill="${C.ink}"/>` +
    `<circle cx="${x + look[0] * r * 0.35 + 2}" cy="${y + look[1] * r * 0.35 - 2.4}" r="${r * 0.18}" fill="#fff"/>`;
};
const line = (d, w = 5, col = C.ink) => `<path d="${d}" fill="none" stroke="${col}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>`;
const hand = (x, y, fill = C.white) => `<circle cx="${x}" cy="${y}" r="6.5" fill="${fill}" stroke="${C.ink}" stroke-width="3.5"/>`;
// Thick "cut paper" stroke shape: hard shadow, ink outline, fill, highlight.
const fat = (d, w, fill, o = {}) =>
  (o.shadow === false ? '' : `<path d="${d}" transform="translate(5 6)" fill="none" stroke="${C.ink}" stroke-width="${w + 8}" stroke-linecap="round" stroke-linejoin="round" opacity=".9"/>`) +
  `<path d="${d}" fill="none" stroke="${C.ink}" stroke-width="${w + 8}" stroke-linecap="round" stroke-linejoin="round"/>` +
  `<path d="${d}" fill="none" stroke="${fill}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>` +
  (o.hi ? `<path d="${o.hi}" fill="none" stroke="#fff" stroke-opacity=".45" stroke-width="${w * 0.22}" stroke-linecap="round"/>` : '');
const dot = (x, y, r = 15, fill = C.sun) =>
  `<g class="ball"><circle cx="${x + 4}" cy="${y + 5}" r="${r + 4}" fill="${C.ink}"/><circle cx="${x}" cy="${y}" r="${r + 4}" fill="${C.ink}"/><circle cx="${x}" cy="${y}" r="${r}" fill="${fill}"/><circle cx="${x - r * .35}" cy="${y - r * .4}" r="${r * .28}" fill="#fff" opacity=".7"/></g>`;
const sparks = (pts, col = C.ink) => pts.map(([x, y, s = 1]) =>
  `<path d="M${x} ${y - 9 * s} L${x} ${y + 9 * s} M${x - 9 * s} ${y} L${x + 9 * s} ${y}" stroke="${col}" stroke-width="${3.5 * s}" stroke-linecap="round"/>`).join('');
// Gentle idle motion inside each SVG; it switches off for reduced motion.
const STYLE = `<style>.blink{animation:blink 5.2s infinite;transform-box:fill-box;transform-origin:center}.ball{animation:ball 2.6s ease-in-out infinite}@keyframes blink{0%,94%,100%{transform:scaleY(1)}96%{transform:scaleY(.1)}}@keyframes ball{0%,100%{transform:translateY(0)}50%{transform:translateY(-6px)}}@media (prefers-reduced-motion:reduce){.blink,.ball{animation:none}}</style>`;
const svg = body => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 -12 240 252">${STYLE}${body}</svg>`;

// ---------------------------------------------------------------- Curio
// A living question mark. When the work is done it straightens into "!".
const HOOK = 'M70 84 C66 44 96 22 126 24 C160 26 178 54 170 82 C163 104 130 108 124 130 L123 150';
const HOOK_HI = 'M80 70 C82 48 100 36 118 34';
const face = (cx, cy, o = {}) => {
  let s = '<g class="blink">' + eye(cx - 13, cy, o.e1 ?? {}) + eye(cx + 13, cy, o.e2 ?? {}) + '</g>';
  s += `<ellipse cx="${cx - 24}" cy="${cy + 11}" rx="6" ry="3.5" fill="${C.pink}"/><ellipse cx="${cx + 24}" cy="${cy + 11}" rx="6" ry="3.5" fill="${C.pink}"/>`;
  const m = o.mouth ?? 'smile', mx = cx, my = cy + 14;
  if (m === 'smile') s += line(`M${mx - 8} ${my} Q${mx} ${my + 8} ${mx + 8} ${my}`, 4.5);
  if (m === 'open') s += `<path d="M${mx - 9} ${my - 2} Q${mx} ${my + 15} ${mx + 9} ${my - 2} Z" fill="${C.ink}" stroke="${C.ink}" stroke-width="2" stroke-linejoin="round"/><path d="M${mx - 5} ${my + 5} Q${mx} ${my + 10} ${mx + 5} ${my + 5}" fill="${C.pink}"/>`;
  if (m === 'o') s += `<ellipse cx="${mx}" cy="${my + 1}" rx="4" ry="5" fill="${C.ink}"/>`;
  if (m === 'flat') s += line(`M${mx - 7} ${my + 1} L${mx + 7} ${my}`, 4.5);
  if (m === 'wobble') s += line(`M${mx - 9} ${my + 2} q3 -4 6 0 t6 0 t6 0`, 4);
  if (m === 'side') s += line(`M${mx - 6} ${my + 2} Q${mx + 2} ${my + 6} ${mx + 9} ${my - 2}`, 4.5);
  return s;
};
const curioFace = o => face(126, 22, o);
const feet = () => `<ellipse cx="110" cy="176" rx="14" ry="7.5" fill="${C.ink}"/><ellipse cx="137" cy="176" rx="14" ry="7.5" fill="${C.ink}"/>`;
const curioBody = (fill = C.ember) => feet() + fat(HOOK, 46, fill, { hi: HOOK_HI });
const bangBody = (fill = C.ember) =>
  `<ellipse cx="110" cy="160" rx="14" ry="7.5" fill="${C.ink}"/><ellipse cx="137" cy="160" rx="14" ry="7.5" fill="${C.ink}"/>` +
  fat('M123 40 L123 130', 50, fill, { hi: 'M110 46 L110 92' });
const bangFace = o => face(123, 52, o);
const L = (x, y) => [x, y];
const arm = (from, ctrl, to, h = true) => line(`M${from[0]} ${from[1]} Q${ctrl[0]} ${ctrl[1]} ${to[0]} ${to[1]}`, 5) + (h ? hand(to[0], to[1]) : '');
const LA = L(100, 136), RA = L(146, 134);
const happy = { happy: true };

export const curio = {
  welcome: () => svg(curioBody() + curioFace({ mouth: 'open' }) +
    arm(RA, [182, 132], [204, 96]) + arm(LA, [80, 142], [80, 162]) +
    line('M212 76 q8 -6 6 -16 M224 90 q10 -2 12 -12', 4) + dot(52, 196, 14)),
  thinking: () => svg(curioBody() + curioFace({ e1: { look: [-0.6, -0.9] }, e2: { look: [-0.6, -0.9] }, mouth: 'side' }) +
    arm(RA, [168, 120], [150, 104]) + arm(LA, [82, 146], [86, 164]) +
    dot(42, 30, 11) + `<circle cx="58" cy="58" r="5" fill="${C.ink}"/><circle cx="52" cy="46" r="3.5" fill="${C.ink}"/>`),
  encouraging: () => svg(curioBody() + curioFace({ e1: happy, e2: happy, mouth: 'open' }) +
    arm(RA, [188, 140], [200, 108], false) + `<rect x="190" y="96" width="20" height="22" rx="7" fill="#fff" stroke="${C.ink}" stroke-width="3.5"/><path d="M195 96 v-12" stroke="${C.ink}" stroke-width="6" stroke-linecap="round"/>` +
    arm(LA, [80, 142], [72, 160]) + dot(50, 200, 13) + sparks([[214, 64, .8], [36, 112, .6]])),
  celebrating: () => svg(bangBody() + bangFace({ e1: happy, e2: happy, mouth: 'open' }) +
    arm([146, 92], [180, 70], [190, 30]) + arm([100, 92], [66, 70], [56, 30]) +
    dot(123, 204, 15) + sparks([[30, 100], [214, 104, .8], [202, 160, .6]]) +
    `<rect x="40" y="136" width="10" height="16" rx="2" fill="${C.cobalt}" transform="rotate(-24 45 144)"/><rect x="196" y="122" width="10" height="16" rx="2" fill="${C.mint}" transform="rotate(30 201 130)"/><circle cx="58" cy="184" r="6" fill="${C.pink}"/><circle cx="186" cy="194" r="5" fill="${C.lilac}"/>`),
  working: () => svg(curioBody() + curioFace({ e1: { look: [-0.5, 0.9] }, e2: { look: [-0.5, 0.9] }, mouth: 'flat' }) +
    `<g transform="rotate(-8 70 180)"><rect x="18" y="160" width="80" height="54" rx="6" fill="#fff" stroke="${C.ink}" stroke-width="4"/><path d="M30 176 h50 M30 188 h40 M30 200 h46" stroke="${C.ink}" stroke-width="3" opacity=".35" stroke-linecap="round"/></g>` +
    arm(LA, [84, 150], [88, 168], false) + `<g transform="rotate(32 92 170)"><rect x="86" y="140" width="11" height="40" rx="3" fill="${C.sun}" stroke="${C.ink}" stroke-width="3"/><path d="M86 180 l5.5 10 l5.5 -10 z" fill="${C.ink}"/></g>` + arm(RA, [168, 146], [176, 160])),
  waiting: () => svg(curioBody() + curioFace({ e1: { closed: true }, e2: { look: [0.7, -0.4] }, mouth: 'flat' }) +
    arm(RA, [166, 150], [172, 160]) + arm(LA, [82, 148], [86, 160]) +
    `<g transform="translate(196 186)"><circle r="22" fill="#fff" stroke="${C.ink}" stroke-width="4"/><path d="M0 -12 V0 L9 6" fill="none" stroke="${C.ink}" stroke-width="4" stroke-linecap="round"/></g>` +
    `<path d="M30 40 h14 l-14 15 h14" fill="none" stroke="${C.ink}" stroke-width="3.5" stroke-linecap="round" stroke-linejoin="round" opacity=".6"/><path d="M48 22 h10 l-10 11 h10" fill="none" stroke="${C.ink}" stroke-width="3.5" stroke-linecap="round" stroke-linejoin="round" opacity=".45"/>`),
  success: () => svg(curioBody(C.mint) + curioFace({ e1: happy, e2: happy, mouth: 'smile' }) +
    arm(RA, [186, 132], [204, 104]) + arm(LA, [80, 142], [72, 160]) +
    `<g transform="translate(48 196)"><circle r="20" fill="${C.sun}" stroke="${C.ink}" stroke-width="4"/><path d="M-9 0 l6 7 l12 -13" fill="none" stroke="${C.ink}" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/></g>`),
  confused: () => svg(`<g transform="rotate(-10 120 110)">${curioBody()}${curioFace({ e1: { swirl: true }, e2: { look: [-0.5, -0.5] }, mouth: 'wobble' })}</g>` +
    arm(LA, [70, 130], [60, 104]) + arm(RA, [170, 150], [176, 164]) +
    `<g transform="translate(204 50) rotate(14) scale(1.5)"><path d="M-7 -6 C-7 -14 7 -14 7 -6 C7 0 0 0 0 6" fill="none" stroke="${C.cobalt}" stroke-width="5" stroke-linecap="round"/><circle cy="14" r="3.2" fill="${C.cobalt}"/></g><g transform="translate(34 56) rotate(-14) scale(1.1)"><path d="M-7 -6 C-7 -14 7 -14 7 -6 C7 0 0 0 0 6" fill="none" stroke="${C.lilac}" stroke-width="5" stroke-linecap="round"/><circle cy="14" r="3.2" fill="${C.lilac}"/></g>` + dot(200, 198, 12)),
  empty: () => svg(`<path d="M18 168 L50 136 H190 L222 168 Z" fill="${C.cream}" stroke="${C.ink}" stroke-width="4" stroke-linejoin="round"/>` +
    `<g transform="translate(0 2)">${fat(HOOK, 46, C.ember, { hi: HOOK_HI })}${curioFace({ e1: { look: [0, 1] }, e2: { look: [0, 1] }, mouth: 'o' })}</g>` +
    `<path d="M18 168 H222 V218 H18 Z" fill="${C.sun}" stroke="${C.ink}" stroke-width="4" stroke-linejoin="round"/><path d="M90 194 h60" stroke="${C.ink}" stroke-width="4" stroke-linecap="round" opacity=".35"/>` +
    arm([100, 146], [86, 156], [74, 168]) + arm([146, 146], [160, 156], [170, 168])),
  complete: () => svg(bangBody() + bangFace({ e1: happy, e2: happy, mouth: 'open' }) +
    arm([146, 96], [176, 86], [190, 50]) + `<path d="M190 52 V8" stroke="${C.ink}" stroke-width="4"/><path d="M190 10 L228 20 L190 32 Z" fill="${C.sun}" stroke="${C.ink}" stroke-width="3.5" stroke-linejoin="round"/>` + hand(190, 50) +
    arm([100, 100], [78, 110], [72, 132]) +
    `<g transform="translate(123 108)"><path d="M-12 -30 L-5 -8 M12 -30 L5 -8" stroke="${C.cobalt}" stroke-width="7"/><circle r="13" fill="${C.sun}" stroke="${C.ink}" stroke-width="3.5"/><path d="M0 -6 l2 4 4 1 -3 3 1 4 -4 -2 -4 2 1 -4 -3 -3 4 -1z" fill="${C.ink}"/></g>` +
    dot(123, 204, 15) + sparks([[34, 120], [44, 56, .7], [212, 130, .8]]) +
    `<rect x="30" y="166" width="10" height="16" rx="2" fill="${C.cobalt}" transform="rotate(-24 35 174)"/><rect x="200" y="172" width="10" height="16" rx="2" fill="${C.mint}" transform="rotate(30 205 180)"/><circle cx="66" cy="204" r="6" fill="${C.pink}"/>`)
};

// ---------------------------------------------------------------- Logos
// A. The "Aha" mark: a question hook that resolves into a spark.
export const ahaMark = (o = {}) => {
  const fg = o.fg ?? C.ember, ink = o.ink ?? C.ink, dotc = o.dot ?? C.sun;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${o.tight ? '9 -2 48 68' : '0 0 64 64'}">` +
    (o.tile ? `<rect width="64" height="64" rx="16" fill="${o.tile}"/>` : '') +
    `<path d="M18 22 C18 11 26 6 34 6 C44 6 50 13 49 21 C48 30 36 31 34 40 L34 42" fill="none" stroke="${ink}" stroke-width="${o.small ? 14 : 13}" stroke-linecap="round" stroke-linejoin="round"/>` +
    `<path d="M18 22 C18 11 26 6 34 6 C44 6 50 13 49 21 C48 30 36 31 34 40 L34 42" fill="none" stroke="${fg}" stroke-width="${o.small ? 8 : 7.5}" stroke-linecap="round" stroke-linejoin="round"/>` +
    `<path d="M34 50 l2.6 5.4 5.4 2.6 -5.4 2.6 -2.6 5.4 -2.6 -5.4 -5.4 -2.6 5.4 -2.6z" transform="translate(0 -6)" fill="${dotc}" stroke="${ink}" stroke-width="2.6" stroke-linejoin="round"/></svg>`;
};
