// The words on the charging-mode charts, in English and Czech.
// Czech keeps the mode names and "export" in English, as the manual does.

export const strings = {
  en: {
    caption: {
      solar: "Solar: the home battery first, then the car gets what's left.",
      forecasted: 'Forecasted: the car gets the strong midday sun, and the battery is still full by evening.',
      'solar-grid': 'Solar + grid: even a weak sun charges the car, with a little from the grid.',
      fast: 'Fast (no battery): full power now, from the sun and the grid; the home battery stays out of it.',
      targeted: 'Targeted: 22 kWh by 07:00, from the sun first and the grid only for the rest.',
    },
    day: { sunny: 'A typical sunny day', hazy: 'A hazy day' },
    legend: {
      house: 'House',
      battery: 'Home battery',
      carSun: 'Car from the sun',
      carGrid: 'Car from the grid',
      export: 'Export',
      soc: 'Home battery level',
    },
    marker: { 'full-by': 'Battery full by 19:00', 'plugged-in': 'Plugged in', departure: 'Departure' },
    desc: {
      solar:
        'A typical sunny day. The sun first fills the home battery; until it is full, sun the battery cannot take is exported. Only then does the car charge, from late morning to the afternoon, whenever the sun is strong enough.',
      forecasted:
        'A typical sunny day. The home battery takes the weak morning and evening sun, the car charges through the strong midday sun, and the battery level still reaches 100 % by 19:00.',
      'solar-grid':
        'A hazy day. Whenever the sun gives at least 2 kW, the car charges at its minimum power and the grid adds what the sun is missing. With less sun the car pauses, and it stops when the sun is over.',
      fast:
        'A morning after the night: the car is plugged in at 07:00 and leaves at 09:00. It charges at full power the whole time: the weak morning sun covers a little, the grid the rest, and the home battery level stays where it was.',
      targeted:
        'The car is plugged in at 14:00 and needs 22 kWh by 07:00. It charges from the afternoon sun with a thin layer from the grid on top, and the grid tops up the weakening evening sun. It finishes in the evening, long before departure, and buys nothing at night.',
    },
  },
  cs: {
    caption: {
      solar: 'Solar: nejdřív domácí baterie, auto dostane, co zbude.',
      forecasted: 'Forecasted: auto dostane silné polední slunce a baterie je večer přesto plná.',
      'solar-grid': 'Solar + grid: i slabé slunce nabíjí auto, trochu přidá síť.',
      fast: 'Fast (no battery): plný výkon hned, ze slunce a ze sítě; domácí baterie zůstane stranou.',
      targeted: 'Targeted: 22 kWh do 7:00, nejdřív ze slunce, ze sítě jen zbytek.',
    },
    day: { sunny: 'Typický slunečný den', hazy: 'Zamžený den' },
    legend: {
      house: 'Dům',
      battery: 'Domácí baterie',
      carSun: 'Auto ze slunce',
      carGrid: 'Auto ze sítě',
      export: 'Export',
      soc: 'Stav domácí baterie',
    },
    marker: { 'full-by': 'Baterie plná do 19:00', 'plugged-in': 'Zapojeno', departure: 'Odjezd' },
    desc: {
      solar:
        'Typický slunečný den. Slunce nejdřív nabíjí domácí baterii; dokud není plná, jde slunce, které baterie nepojme, do exportu. Teprve potom se nabíjí auto, od pozdního dopoledne do odpoledne, kdykoli je slunce dost silné.',
      forecasted:
        'Typický slunečný den. Domácí baterie dostane slabé ranní a večerní slunce, auto se nabíjí ze silného poledního slunce a baterie je přesto v 19:00 na 100 %.',
      'solar-grid':
        'Zamžený den. Kdykoli slunce dává aspoň 2 kW, auto se nabíjí nejmenším výkonem a síť přidá, co slunci chybí. Při slabším slunci auto čeká a když slunce skončí, nabíjení skončí také.',
      fast:
        'Ráno po noci: auto se zapojí v 7:00 a odjíždí v 9:00. Celou dobu se nabíjí plným výkonem: slabé ranní slunce pokryje trochu, zbytek síť a domácí baterie zůstane na své úrovni.',
      targeted:
        'Auto se zapojí ve 14:00 a do 7:00 potřebuje 22 kWh. Nabíjí se z odpoledního slunce s tenkou vrstvou ze sítě navrch a slábnoucí večerní slunce doplní síť. Skončí večer, dlouho před odjezdem, a v noci nekupuje nic.',
    },
  },
};
