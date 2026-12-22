import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { MODES, simulate } from './model.mjs';
import { render, wrap, THEMES } from './render.mjs';
import { strings } from './strings.mjs';
import { outputs } from '../mode-charts.mjs';

const LANGS = ['en', 'cs'];
const cli = fileURLToPath(new URL('../mode-charts.mjs', import.meta.url));
const each = (fn) => MODES.forEach((mode) => LANGS.forEach((lang) => fn(mode, lang)));
const escape = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/'/g, '&#39;');

test('has title and desc', () => {
  each((mode, lang) => {
    const svg = render(simulate(mode), { mode, lang, theme: 'light' });
    assert.match(svg, /<title>[^<]+<\/title>/);
    assert.match(svg, /<desc>[^<]+<\/desc>/);
  });
});

test('caption is shown', () => {
  each((mode, lang) => {
    const svg = render(simulate(mode), { mode, lang, theme: 'light' });
    for (const line of wrap(strings[lang].caption[mode], 70)) assert.ok(svg.includes(`>${escape(line)}<`), line);
  });
});

test('captions fit in two lines', () => {
  each((mode, lang) => assert.ok(wrap(strings[lang].caption[mode], 70).length <= 2, `${mode} ${lang}`));
});

test('render is deterministic', () => {
  each((mode, lang) => {
    const a = render(simulate(mode), { mode, lang, theme: 'dark' });
    assert.equal(a, render(simulate(mode), { mode, lang, theme: 'dark' }));
    assert.doesNotMatch(a, /\d\.\d{3,}/);
  });
});

test('dark differs from light', () => {
  const light = render(simulate('solar'), { mode: 'solar', lang: 'en', theme: 'light' });
  const dark = render(simulate('solar'), { mode: 'solar', lang: 'en', theme: 'dark' });
  assert.notEqual(light, dark);
  assert.ok(!light.includes(THEMES.dark.bg));
  assert.ok(!dark.includes(THEMES.light.bg));
});

test('check mode reports stale file', () => {
  const root = mkdtempSync(join(tmpdir(), 'mode-charts-'));
  assert.equal(spawnSync('node', [cli, '--root', root]).status, 0);
  assert.equal(spawnSync('node', [cli, '--root', root, '--check']).status, 0);
  const stale = join(root, 'docs/images/mode-fast.svg');
  writeFileSync(stale, readFileSync(stale, 'utf8').replace('</svg>', '<!-- edited --></svg>'));
  const check = spawnSync('node', [cli, '--root', root, '--check'], { encoding: 'utf8' });
  assert.equal(check.status, 1);
  assert.match(check.stdout + check.stderr, /docs\/images\/mode-fast\.svg/);
});

test('compact chart has no caption and is narrow', () => {
  each((mode, lang) => {
    const svg = render(simulate(mode), { mode, lang, theme: 'light', compact: true });
    assert.match(svg, /^<svg [^>]*width="560"/);
    assert.ok(!svg.includes('class="caption"'));
    assert.match(svg, /<title>[^<]+<\/title>/);
  });
});

test('outputs include the compact charts for the manual', () => {
  const paths = outputs('/r').map((f) => f.path);
  assert.equal(paths.length, 50);
  assert.ok(paths.includes('/r/docs/manual/src/assets/diagrams/mode-targeted-small-dark.cs.svg'));
});
