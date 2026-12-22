// The model day behind the charging-mode charts: one idealised day, and what each mode does with it.
// Not the controller's code: a simplified model of the rules the manual describes, tuned to read clearly.
// Power in kW, 15-minute steps, t in minutes from 00:00 of the first day.

export const MODES = ['solar', 'forecasted', 'solar-grid', 'fast', 'targeted'];

export const STEP = 15;
const H = STEP / 60;

export const DAY = {
  sunrise: 5 * 60 + 30,
  noon: 13 * 60,
  sunset: 20 * 60 + 30,
  pvPeak: { sunny: 6.9, hazy: 3.4 }, // surplus peaks at 6.5 / 3.0 kW over the 0.4 kW house
  shape: 2, // cos^shape between sunrise and sunset
};

export const BATTERY = { capacityKWh: 9, socStart: 25, maxChargeKW: 3, efficiency: 0.95 };
export const CAR = { minKW: 4.1, maxKW: 11 };

const hm = (h, m = 0) => h * 60 + m;

function pvAt(t, kind) {
  const d = ((t % 1440) + 1440) % 1440;
  if (d <= DAY.sunrise || d >= DAY.sunset) return 0;
  const half = (DAY.sunset - DAY.sunrise) / 2;
  const x = ((d - DAY.noon) / half) * (Math.PI / 2);
  return DAY.pvPeak[kind] * Math.pow(Math.cos(x), DAY.shape);
}

function houseAt(t) {
  const d = ((t % 1440) + 1440) % 1440;
  if (d >= hm(6, 30) && d < hm(8, 30)) return 0.9; // breakfast
  if (d >= hm(17, 30) && d < hm(21, 30)) return 0.8; // the evening rise
  return 0.4;
}

export function modelDay(kind, from = hm(5), to = hm(21)) {
  const steps = [];
  for (let t = from; t < to; t += STEP) steps.push({ t, pv: pvAt(t, kind), house: houseAt(t) });
  return steps;
}

const surplus = (s) => Math.max(s.pv - s.house, 0);
const socGain = (kW) => ((kW * H * BATTERY.efficiency) / BATTERY.capacityKWh) * 100;
const socLoss = (kW) => ((kW * H) / BATTERY.capacityKWh) * 100;

// Reserve the battery's need out of the sun, latest steps before the deadline first (the controller's backward pass).
// Steps whose surplus is below the car's minimum go to the battery anyway, so they are booked first.
export function bookBattery(steps, socStart, deadlineT) {
  const book = steps.map(() => 0);
  let needKW15 = ((100 - socStart) / 100) * BATTERY.capacityKWh / BATTERY.efficiency / H; // in kW·steps
  steps.forEach((s, i) => {
    if (s.t >= deadlineT || needKW15 <= 0) return;
    const sp = surplus(s);
    if (sp > 0 && sp < CAR.minKW) {
      book[i] = Math.min(sp, BATTERY.maxChargeKW, needKW15);
      needKW15 -= book[i];
    }
  });
  for (let i = steps.length - 1; i >= 0 && needKW15 > 0; i--) {
    if (steps[i].t >= deadlineT || book[i] > 0) continue;
    const take = Math.min(surplus(steps[i]), BATTERY.maxChargeKW, needKW15);
    book[i] = take;
    needKW15 -= take;
  }
  return book;
}

// Runs a mode over the steps. decide(step, i, soc) -> { car: kW asked for, hold: battery kept out of the house }.
function run(steps, decide) {
  let soc = BATTERY.socStart;
  return steps.map((s, i) => {
    const { car = 0, hold = false, batteryCap = Infinity } = decide(s, i, soc);
    const sp = surplus(s);
    const carSun = Math.min(sp, car);
    const carGrid = car - carSun;
    const room = ((100 - soc) / 100) * BATTERY.capacityKWh / BATTERY.efficiency / H;
    const battery = Math.min(sp - carSun, BATTERY.maxChargeKW, room, batteryCap);
    const exp = sp - carSun - battery;
    const row = { t: s.t, pv: s.pv, house: s.house, battery, carSun, carGrid, export: exp, soc };
    soc = Math.min(100, soc + socGain(battery));
    if (s.pv < s.house && !hold) soc = Math.max(0, soc - socLoss(s.house - s.pv));
    return row;
  });
}

const crop = (rows, [from, to]) => rows.filter((r) => r.t >= from && r.t < to);

function solar() {
  const steps = modelDay('sunny');
  let on = false;
  const rows = run(steps, (s, i, soc) => {
    if (soc >= 95) on = true;
    if (soc < 90) on = false;
    const sp = surplus(s);
    return { car: on && sp >= CAR.minKW ? Math.min(sp, CAR.maxKW) : 0 };
  });
  return { span: [hm(5), hm(21)], markers: [], rows };
}

function forecasted() {
  const steps = modelDay('sunny');
  const book = bookBattery(steps, BATTERY.socStart, hm(19));
  const rows = run(steps, (s, i) => {
    const left = surplus(s) - book[i];
    return { car: left >= CAR.minKW ? Math.min(left, CAR.maxKW) : 0 };
  });
  return { span: [hm(5), hm(21)], markers: [{ t: hm(19), key: 'full-by' }], rows };
}

function solarGrid() {
  const steps = modelDay('hazy');
  const rows = run(steps, (s) => {
    const sp = surplus(s);
    if (sp < 2) return {};
    return { car: Math.min(Math.max(sp, CAR.minKW), CAR.maxKW), hold: true };
  });
  return { span: [hm(5), hm(21)], markers: [], rows };
}

function fast() {
  const steps = modelDay('sunny', hm(5), hm(11));
  const [plug, leave] = [hm(7), hm(9)];
  const rows = run(steps, (s) => (s.t >= plug && s.t < leave ? { car: CAR.maxKW, hold: true } : {}));
  return {
    span: [hm(6), hm(10)],
    markers: [{ t: plug, key: 'plugged-in' }, { t: leave, key: 'departure' }],
    rows: crop(rows, [hm(6), hm(10)]),
  };
}

function targeted() {
  const [plug, leave, ready] = [hm(14), hm(31), hm(30, 45)];
  const target = 22;
  const steps = modelDay('sunny', hm(5), hm(32));
  // The battery's booking starts from its level when the car arrives, as the controller replans every poll.
  const plugIndex = steps.findIndex((s) => s.t === plug);
  const socAtPlug = run(steps, () => ({}))[plugIndex].soc;
  const book = bookBattery(steps.slice(plugIndex), socAtPlug, hm(19));
  // The Cheapest pace, after the planner (TargetedChargePlanner.PaceOverWindow): what the sun ahead can't
  // reach is spread over the hours left, on top of the sun. Once the sun can't finish alone, any sun at all is
  // worth running at the charger's floor. A part-filled step is drawn as its average power.
  const left = steps.map((s, i) => (i < plugIndex ? 0 : Math.max(0, surplus(s) - book[i - plugIndex])));
  const usable = steps.map((s) => s.t >= plug && s.t + STEP <= ready);
  const ahead = (i, unaided) =>
    steps.slice(i).reduce((sum, s, k) => {
      const kW = left[i + k];
      return usable[i + k] && (!unaided || kW >= CAR.minKW) ? sum + Math.min(kW, CAR.maxKW) * H : sum;
    }, 0);
  let remaining = target;
  const plan = steps.map((s, i) => {
    if (!usable[i] || remaining <= 1e-9) return 0;
    const sun = left[i];
    const unaidedCanFinish = remaining <= ahead(i, true) + 1e-9;
    if (unaidedCanFinish && sun < CAR.minKW) return 0;
    const gridPace = Math.max(0, remaining - ahead(i, false)) / ((ready - s.t) / 60);
    const want = sun + gridPace;
    const charge = Math.min(Math.max(want, CAR.minKW), CAR.maxKW);
    const wantKWh = !unaidedCanFinish && sun > 0 ? charge * H : want * H;
    const take = Math.min(remaining, wantKWh, charge * H);
    remaining -= take;
    return take / H;
  });
  const rows = run(steps, (s, i) => ({ car: plan[i], hold: plan[i] > surplus(s) }));
  return {
    span: [hm(8), hm(32)],
    markers: [{ t: plug, key: 'plugged-in' }, { t: leave, key: 'departure' }],
    rows: crop(rows, [hm(8), hm(32)]),
  };
}

const BUILD = { solar, forecasted, 'solar-grid': solarGrid, fast, targeted };

export function simulate(mode) {
  const build = BUILD[mode];
  if (!build) throw new Error(`Unknown mode ${mode}`);
  return build();
}
