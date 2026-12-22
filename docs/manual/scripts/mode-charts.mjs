// Writes the charging-mode charts for the manual (en/cs, light/dark) and the repo's mode pages (en, light/dark).
//   node scripts/mode-charts.mjs            write them
//   node scripts/mode-charts.mjs --check    write nothing; exit 1 and list every chart that is missing or stale
//   --root <dir>                            the repository root to write under (default: this repository)
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { MODES, simulate } from './mode-charts/model.mjs';
import { render } from './mode-charts/render.mjs';

const REPO = fileURLToPath(new URL('../../../', import.meta.url));
const THEMES = ['light', 'dark'];
const suffix = (theme) => (theme === 'dark' ? '-dark' : '');

export function outputs(root = REPO) {
  const files = [];
  for (const mode of MODES) {
    const result = simulate(mode);
    for (const theme of THEMES) {
      for (const lang of ['en', 'cs']) {
        files.push({
          path: join(root, 'docs/manual/src/assets/diagrams', `mode-${mode}${suffix(theme)}.${lang}.svg`),
          svg: render(result, { mode, lang, theme }),
        });
        files.push({
          path: join(root, 'docs/manual/src/assets/diagrams', `mode-${mode}-small${suffix(theme)}.${lang}.svg`),
          svg: render(result, { mode, lang, theme, compact: true }),
        });
      }
      files.push({
        path: join(root, 'docs/images', `mode-${mode}${suffix(theme)}.svg`),
        svg: render(result, { mode, lang: 'en', theme }),
      });
    }
  }
  return files;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const rootAt = args.indexOf('--root');
  const root = rootAt >= 0 ? args[rootAt + 1] : REPO;
  const files = outputs(root);
  if (args.includes('--check')) {
    const stale = files.filter((f) => !existsSync(f.path) || readFileSync(f.path, 'utf8') !== f.svg);
    for (const f of stale) console.log(`stale: ${relative(root, f.path)}`);
    if (stale.length) {
      console.log('The charging-mode charts are out of date: run `npm run charts` in docs/manual.');
      process.exit(1);
    }
    console.log(`${files.length} charging-mode charts are up to date.`);
  } else {
    for (const f of files) {
      mkdirSync(dirname(f.path), { recursive: true });
      writeFileSync(f.path, f.svg);
    }
    console.log(`Wrote ${files.length} charging-mode charts.`);
  }
}
