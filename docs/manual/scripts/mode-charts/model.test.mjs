import { test } from 'node:test';
import assert from 'node:assert/strict';
import { simulate, MODES } from './model.mjs';

const at = (rows, h, m = 0) => rows.find((r) => r.t === h * 60 + m);
const car = (r) => r.carSun + r.carGrid;
const kWh = (rows) => rows.reduce((s, r) => s + car(r) * 0.25, 0);

test('energy balance', () => {
  for (const mode of MODES) {
    for (const r of simulate(mode).rows) {
      if (r.pv >= r.house) {
        assert.ok(Math.abs(r.pv - (r.house + r.battery + r.carSun + r.export)) < 1e-9, `${mode} ${r.t}`);
      } else {
        assert.equal(r.battery + r.carSun + r.export, 0, `${mode} ${r.t}`);
      }
      assert.ok(r.carGrid >= 0);
      assert.ok(r.soc >= 0 && r.soc <= 100, `${mode} soc ${r.soc}`);
    }
  }
});

test('solar waits for a full battery', () => {
  const { rows } = simulate('solar');
  const full = rows.findIndex((r) => r.soc >= 95);
  assert.ok(full > 0);
  rows.forEach((r, i) => {
    if (r.carSun > 0) assert.ok(i >= full, `car before full at ${r.t}`);
    assert.ok(r.carSun === 0 || r.carSun >= 4.1);
    assert.equal(r.carGrid, 0);
  });
});

test('forecasted fills the battery by 19:00', () => {
  const { rows } = simulate('forecasted');
  assert.ok(at(rows, 19).soc >= 99.5, `soc at 19:00 ${at(rows, 19).soc}`);
  assert.ok(at(rows, 13).carSun > 0);
  rows.filter((r) => r.t < 9 * 60).forEach((r) => assert.equal(r.carSun, 0));
  rows.forEach((r) => assert.equal(r.carGrid, 0));
  assert.ok(kWh(rows) > kWh(simulate('solar').rows));
});

test('solar-grid on a hazy day', () => {
  const { rows } = simulate('solar-grid');
  assert.ok(Math.max(...rows.map((r) => r.pv - r.house)) <= 3.1);
  rows.forEach((r) => {
    if (car(r) > 0) {
      assert.ok(car(r) >= 4.1 - 1e-9);
      assert.ok(r.pv - r.house >= 2);
    }
  });
  assert.ok(rows.some((r) => r.carGrid > 0));
  const lastSun = Math.max(...rows.filter((r) => r.pv - r.house >= 2).map((r) => r.t));
  rows.filter((r) => r.t > lastSun).forEach((r) => assert.equal(car(r), 0));
});

test('fast at full power', () => {
  const { span, markers, rows } = simulate('fast');
  assert.deepEqual(span, [6 * 60, 10 * 60]);
  assert.deepEqual(markers, [
    { t: 7 * 60, key: 'plugged-in' },
    { t: 9 * 60, key: 'departure' },
  ]);
  const inside = rows.filter((r) => r.t >= 7 * 60 && r.t < 9 * 60);
  inside.forEach((r) => {
    assert.ok(Math.abs(car(r) - 11) < 1e-9);
    assert.equal(r.soc, inside[0].soc);
  });
  rows.filter((r) => !inside.includes(r)).forEach((r) => assert.equal(car(r), 0));
});

test('targeted delivers 22 kWh by 06:45, buying under the sun', () => {
  const { span, markers, rows } = simulate('targeted');
  assert.deepEqual(span, [8 * 60, 32 * 60]);
  assert.deepEqual(markers, [
    { t: 14 * 60, key: 'plugged-in' },
    { t: 31 * 60, key: 'departure' },
  ]);
  const before = rows.filter((r) => r.t < 30 * 60 + 45);
  assert.ok(Math.abs(kWh(before) - 22) <= 0.05, `delivered ${kWh(before)}`);
  assert.ok(rows.some((r) => r.t >= 14 * 60 && r.t < 17 * 60 && r.carSun > 0));
  // Cheapest adds what the sun can't cover to the sun, from now on, and runs any sun at the charger's floor once
  // the sun can't finish alone: it buys under the sun, finishes in the evening, and buys nothing at night.
  rows.filter((r) => r.carGrid > 0).forEach((r) => assert.ok(r.pv > 0, `grid after dark at ${r.t}`));
  rows.filter((r) => r.t >= 14 * 60 && r.t < 16 * 60).forEach((r) => assert.ok(r.carGrid > 0 && r.carGrid < 1, `pace at ${r.t}`));
  rows.filter((r) => r.t >= 21 * 60).forEach((r) => assert.equal(car(r), 0));
  // The car never charges after the ready time.
  rows.filter((r) => r.t >= 30 * 60 + 45).forEach((r) => assert.equal(car(r), 0));
});
