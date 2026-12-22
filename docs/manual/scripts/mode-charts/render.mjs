// Draws one charging-mode chart as an SVG document, from a simulate() result.
import { STEP } from './model.mjs';
import { strings } from './strings.mjs';

export const THEMES = {
  light: {
    bg: '#ffffff', text: '#1f2328', muted: '#59636e', axis: '#d0d7de', band: '#f6f8fa',
    house: '#afb8c1', battery: '#4ac26b', carSun: '#54aeff', carGrid: '#0550ae', export: '#eac54f',
    soc: '#1a7f37',
  },
  dark: {
    bg: '#0d1117', text: '#e6edf3', muted: '#9198a1', axis: '#3d444d', band: '#151b23',
    house: '#656c76', battery: '#2ea043', carSun: '#79c0ff', carGrid: '#1f6feb', export: '#bb8009',
    soc: '#3fb950',
  },
};

const SERIES = ['house', 'battery', 'carSun', 'carGrid', 'export'];
const DAY_KIND = { 'solar-grid': 'hazy' };
const Y_MAX = { fast: 12, targeted: 12 };
const FONT = "-apple-system, 'Segoe UI', Helvetica, Arial, sans-serif";

const PAD_L = 64;
const PAD_R = 28;

// Numbers in the SVG: at most one decimal, so the output is the same on every run.
const n = (v) => String(Number(v.toFixed(1)));
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/'/g, '&#39;');
const clock = (t) => `${String(Math.floor(t / 60) % 24).padStart(2, '0')}:${String(t % 60).padStart(2, '0')}`;

export function wrap(text, width) {
  const lines = [];
  let line = '';
  for (const word of text.split(' ')) {
    if (line && (line + ' ' + word).length > width) {
      lines.push(line);
      line = word;
    } else line = line ? line + ' ' + word : word;
  }
  if (line) lines.push(line);
  return lines;
}

// The part of each series a stacked area draws: the house only as far as the sun covers it.
const drawn = (r) => ({ ...r, house: Math.min(r.house, r.pv) });

// compact: no caption and a narrower drawing, so the text stays readable when the page shows it small.
export function render({ span, markers, rows }, { mode, lang, theme, compact = false }) {
  const W = compact ? 560 : 960;
  const c = THEMES[theme];
  const s = strings[lang];
  const caption = wrap(s.caption[mode], 70);
  const yMax = Y_MAX[mode] ?? 7;
  const [from, to] = span;
  const x = (t) => PAD_L + ((t - from) / (to - from)) * (W - PAD_L - PAD_R);

  const out = [];
  let y = 0;
  if (!compact) {
    y = 34;
    caption.forEach((line) => {
      out.push(`<text x="${PAD_L}" y="${y}" class="caption">${esc(line)}</text>`);
      y += 25;
    });
    out.push(`<text x="${PAD_L}" y="${y - 4}" class="sub">${esc(s.day[DAY_KIND[mode] ?? 'sunny'])}</text>`);
  }

  // The home battery level, 0–100 %, in a strip above the chart.
  const stripTop = y + 18;
  const stripH = 46;
  const ys = (soc) => stripTop + stripH - (soc / 100) * stripH;
  out.push(`<rect x="${PAD_L}" y="${stripTop}" width="${n(W - PAD_L - PAD_R)}" height="${stripH}" class="band"/>`);
  out.push(`<text x="${PAD_L - 8}" y="${stripTop + 5}" class="tick" text-anchor="end">100 %</text>`);
  out.push(`<text x="${PAD_L - 8}" y="${stripTop + stripH + 4}" class="tick" text-anchor="end">0 %</text>`);
  const socPts = rows.map((r) => `${n(x(r.t + STEP / 2))},${n(ys(r.soc))}`).join(' ');
  out.push(`<polyline points="${socPts}" class="soc"/>`);

  // The stacked areas.
  const top = stripTop + stripH + 26;
  const h = 260;
  const yk = (kW) => top + h - (kW / yMax) * h;
  for (let kW = 0; kW <= yMax; kW += 2) {
    out.push(`<line x1="${PAD_L}" x2="${W - PAD_R}" y1="${n(yk(kW))}" y2="${n(yk(kW))}" class="grid"/>`);
    out.push(`<text x="${PAD_L - 8}" y="${n(yk(kW) + 4)}" class="tick" text-anchor="end">${kW} kW</text>`);
  }
  const shown = SERIES.filter((k) => rows.some((r) => drawn(r)[k] > 0.01));
  const base = rows.map(() => 0);
  for (const k of SERIES) {
    const upper = rows.map((r, i) => base[i] + drawn(r)[k]);
    if (shown.includes(k)) {
      const pts = [];
      rows.forEach((r, i) => pts.push(`${n(x(r.t))},${n(yk(upper[i]))}`, `${n(x(r.t + STEP))},${n(yk(upper[i]))}`));
      for (let i = rows.length - 1; i >= 0; i--) {
        pts.push(`${n(x(rows[i].t + STEP))},${n(yk(base[i]))}`, `${n(x(rows[i].t))},${n(yk(base[i]))}`);
      }
      out.push(`<polygon points="${pts.join(' ')}" fill="${c[k]}"/>`);
    }
    upper.forEach((u, i) => (base[i] = u));
  }

  // Hours along the bottom.
  const hours = (to - from) / 60;
  const every = (hours <= 4 ? 60 : hours <= 16 ? 120 : 180) * (compact ? 2 : 1);
  for (let t = Math.ceil(from / every) * every; t <= to; t += every) {
    out.push(`<line x1="${n(x(t))}" x2="${n(x(t))}" y1="${top + h}" y2="${top + h + 5}" class="axis"/>`);
    out.push(`<text x="${n(x(t))}" y="${top + h + 20}" class="tick" text-anchor="middle">${clock(t)}</text>`);
  }
  out.push(`<line x1="${PAD_L}" x2="${W - PAD_R}" y1="${top + h}" y2="${top + h}" class="axis"/>`);

  // Markers: a dashed line through the strip and the chart, labelled above the chart.
  for (const m of markers) {
    const mx = x(m.t);
    // Beside the line, never across it: to the left in the right half of the chart, to the right otherwise.
    const anchor = mx > (PAD_L + W - PAD_R) / 2 ? 'end' : 'start';
    const dx = anchor === 'end' ? -6 : 6;
    out.push(`<line x1="${n(mx)}" x2="${n(mx)}" y1="${stripTop}" y2="${top + h}" class="marker"/>`);
    out.push(`<text x="${n(mx + dx)}" y="${top - 8}" class="mlabel" text-anchor="${anchor}">${esc(s.marker[m.key])}</text>`);
  }

  // The legend: only what this chart shows, then the battery level line.
  let lx = PAD_L;
  let ly = top + h + 50;
  const item = (draw, label) => {
    const w = 22 + label.length * 7.4 + 22;
    if (lx + w > W - PAD_R) {
      lx = PAD_L;
      ly += 24;
    }
    out.push(draw(lx, ly), `<text x="${n(lx + 22)}" y="${n(ly + 11)}" class="legend">${esc(label)}</text>`);
    lx += w;
  };
  for (const k of shown) item((a, b) => `<rect x="${n(a)}" y="${n(b)}" width="14" height="14" rx="2" fill="${c[k]}"/>`, s.legend[k]);
  item((a, b) => `<line x1="${n(a)}" x2="${n(a + 14)}" y1="${n(b + 7)}" y2="${n(b + 7)}" class="soc"/>`, s.legend.soc);

  const H = ly + 34;
  return [
    `<svg xmlns="http://www.w3.org/2000/svg" width="${W}" height="${H}" viewBox="0 0 ${W} ${H}" font-family="${FONT}">`,
    `  <title>${esc(s.caption[mode])}</title>`,
    `  <desc>${esc(s.desc[mode])}</desc>`,
    '  <style>',
    `    .caption { font-size: 19px; font-weight: 700; fill: ${c.text}; }`,
    `    .sub { font-size: 14px; fill: ${c.muted}; }`,
    `    .tick { font-size: 12px; fill: ${c.muted}; }`,
    `    .legend { font-size: 13px; fill: ${c.text}; }`,
    `    .mlabel { font-size: 13px; font-weight: 600; fill: ${c.text}; }`,
    `    .band { fill: ${c.band}; stroke: ${c.axis}; }`,
    `    .grid { stroke: ${c.axis}; stroke-width: 1; }`,
    `    .axis { stroke: ${c.muted}; stroke-width: 1; }`,
    `    .marker { stroke: ${c.muted}; stroke-width: 1.5; stroke-dasharray: 5 4; }`,
    `    .soc { fill: none; stroke: ${c.soc}; stroke-width: 2.5; }`,
    '  </style>',
    `  <rect x="0" y="0" width="${W}" height="${H}" fill="${c.bg}"/>`,
    ...out.map((l) => '  ' + l),
    '</svg>',
    '',
  ].join('\n');
}
