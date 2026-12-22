# HTTP API (the `Api` section)

Everything the controller can see, and the actions that change something, for **programs rather than
people** — a script, a dashboard, the [Home Assistant integration](HOME_ASSISTANT.md#the-gleanvolt-integration),
or an MCP server that lets an LLM answer questions about this installation and act on it. It is described by [OpenAPI](https://www.openapis.org/), so a client can be
generated from the document. Every action is one the web UI already has; the API adds no capability
of its own.

**Every field is in a base unit, and its name says which**: power in W (`…Watts`), energy in Wh
(`…Wh`), durations in seconds (`…Seconds`), distance in metres (`…Metres`), pressure in Pa
(`…Pascals`), percentages 0–100 (`…Percent`). Timestamps are ISO-8601 with an offset. Enums are
camel-cased names (`fastNoBattery`).

## Switching it on

**It is off by default**, because two of its endpoints write to hardware, and anything that writes is
switched on knowingly. It shares the web UI's port (8090).

**In the web UI**, on **Settings → Integrations → API access**: switch it on, type the client's name, and **Create key** makes a random key and keeps it in the
secret store. The API can't be switched on without a key. **Restart** on **Settings → System** applies
it.

**Optionally, in configuration** — a key saved in the web UI wins over one with the same name here:

```bash
Api__Enabled=true
Api__Keys__claude-mcp=<a secret; e.g. from openssl rand -hex 32>
```

| Setting | Default | Meaning |
|---|---|---|
| `Api:Enabled` | `false` | Master switch. While false **no route is mapped and no document is served**. |
| `Api:Keys` | *(empty)* | The keys that may call it, as `name → secret`. Enabled with none is a **startup failure**. |
| `Api:MaxQueryRange` | `31.00:00:00` | The widest span one history query may ask for. |
| `Api:MaxSessions` | `500` | The most sessions one listing may return. |

**The key's name** is what the log and the charging session record as the source of an action —
`Api__Keys__claude-mcp` produces *"API (claude-mcp) started Targeted"* — so give each client its own
key. The [Home Assistant integration](HOME_ASSISTANT.md#the-gleanvolt-integration) expects one
named `home-assistant`, so what it starts is recorded as *"API (home-assistant) started Targeted"*.

Present one as a bearer token on every call that does anything:

```bash
curl http://gleanvolt.local:8090/api/v1/            # no key: what this is, and what it serves
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/status
```

**Settings → Integrations** shows the API's address and keys, with that second command ready to copy.
**Treat a key like a password**: it can stop the charger.

## What it exposes

Everything is under `/api/v1/`. **Two endpoints need no key**, because a browser cannot send one and
neither of them carries anything to act on: `/api/v1/` itself, which says what this is, which
operations exist and how to authenticate, and the OpenAPI document at **`/api/v1/openapi.json`**,
which is the thing a client is generated from. Everything else is behind the key.

| Endpoint | Answers |
|---|---|
| `GET /` | What this is, where the document is, how to authenticate, and every operation this build serves. **No key.** |
| `GET /site` | Which installation this is: name, id, address, coordinates, the array's bearing, tilt, capacity and loss factor, and the inverter with its model and address. Since 1.4 (#445) there is no charger here: it is its plugin's. Ask it first — every other endpoint reports what the controller is *doing*, and two installations answer those identically. |
| `GET /status` | The live snapshot: mode, state, PV, grid, battery power and SOC, EV power and current, the hold, session energy, the running plan, and where the solar forecast came from (`forecast`: `source`, `name`, `issuedAt`, `receivedAt`; `null` with no forecast), and the feed the car is read from (`vehicleSource`: `source`, `external` for an [external provider](WRITING_A_PLUGIN.md#the-vehicle-kind), `name` and `health`; `null` with no feed), and the three day-to-day numbers (`settings`, as `GET /charging/settings` answers), and what the driving mode's price limit is doing (`priceLimit`: `waiting`, `until`, `reason` `aboveLimit` or `noPrice`, `pricePerKwh`, `limitPerKwh`, `knownUntil`; `null` with no limit on; the older `lowTariff` block is deprecated). 503 until the first poll completes. |
| `GET /health` | Which system is answering, the build version, age of the last poll, whether a forecast and a vehicle reading are in hand, where the weather comes from (`weatherSource`: `notProvided` or `external`, #424; `openWeather` until #425) and whether it is configured (`weatherConfigured`), whether the two history databases can be read, and what protects the secrets in the data directory (`secretStore`). |
| `GET /energy/intervals?from=&to=` | The recorded series — solar, forecast solar, import, export, EV, battery in and out, the SOC band, and each window's **coverage**. Each window also carries `exportPricePerKwh`, `exportEarnings` and `exportCurrency` from the resolved export price (the [grid price](WRITING_A_PLUGIN.md#the-grid-price-kind) provider's, or the tariff's fixed one, as `/grid-prices/timeline` gives it): `null` together when the slots don't cover the whole window, never 0. Defaults to the last 24 hours. |
| `GET /energy/days/{date}` | One local day added up, so "how was Tuesday?" is one call rather than 96 rows. `exportEarnings` sums the priced windows (`null` when none is, or when they are in more than one currency); `unpricedExportIntervals` counts the exporting windows it had to leave out. |
| `GET /grid-prices?from=&to=` | The grid price slots as the provider published them: `start`, `end`, `currency`, and `import` and `export`, each `null` or `{spotPerKwh, finalPerKwh}`. `spotPerKwh` is the raw market price, or `null` for history from before grid prices. `finalPerKwh` is on the owner's terms; for import it is before distribution. Prices may be negative. Every slot overlapping the range, oldest first, tomorrow's once published. Defaults to today and tomorrow in local time; `from` alone runs two days on. |
| `GET /grid-prices/timeline?from=&to=` | The resolved prices: what a kWh bought costs and what a kWh sold earns, as the tariff's pricing settings make them. Each stretch has `start`, `end`, `importFinalPerKwh`, `importSpotPerKwh`, `exportFinalPerKwh` and `exportSpotPerKwh`, each `null` when not known; the body's `currency` is the site's. Import fixed is the tariff's price. Import spot is the provider's price plus the tariff's distribution. Export fixed is the tariff's export price, and export spot is the provider's. Stretches split wherever a provider slot or a tariff window does. A day other than today or tomorrow is priced at today's fixed prices. Same range rules as `/grid-prices`. |
| `GET /export-prices?from=&to=` | **Deprecated; use `/grid-prices/timeline`. It is removed in the release after 1.5.** The stretches with a known export price, as `start`, `end`, `pricePerKwh` (the resolved export final price, which may be negative) and `currency`. Same range rules as `/grid-prices`. |
| `GET /sessions?from=&to=&limit=` | Charging sessions, newest first, with the energy split by source. Defaults to the last 30 days. |
| `GET /sessions/{id}` | One session in full: every recorded poll and every notable moment. |
| `GET /forecast` | Today and tomorrow **in full** — period by period plus each day's own median, p10, p90 and peak — from the cached forecast the poll loop is deciding on. `?weather=true` also fetches current conditions, from the selected weather source; a figure the source didn't report is `null` (#424). See [The forecast agrees with itself](#the-forecast). |
| `GET /vehicle` | What the car last said — SOC, range, plug and charge state — **and how old the reading is**. |
| `POST /plans/targeted/preview` | What a targeted charge *would* do. Writes to nothing. |
| `POST /charging/start` | Start a mode (`solar`, `forecasted`, `solarGrid`, `fastNoBattery`, `targeted`). `targeted` needs a `target`; `fastNoBattery` takes an optional `fast` amount and departure. |
| `POST /charging/start/targeted` | Start a targeted charge under an edited plan's limits. Same body as the preview. |
| `POST /charging/stop` | Stop charging and clear any standing target. |
| `PUT /battery-hold` | Arm or release the battery discharge hold. |
| `GET /grid-export` | Whether [grid export](#grid-export) control is enabled, whether export is on and why, and the export price against the minimum. |
| `PUT /grid-export/settings` | What the Grid export tab sets: enable export control and its dry run, the minimum export price and the maximum export power. |
| `GET /charging/price-limit` | The price limit of `fastNoBattery` and `solarGrid`: each `{"enabled": true, "maxPricePerKwh": 2.10}`, plus `lowTariffPricePerKwh` (the tariff's low price: the limit that means "low tariff only") and `currency`. |
| `PUT /charging/price-limit` | Set either or both, e.g. `{"solarGrid": {"enabled": true, "maxPricePerKwh": 2.10}}`; a mode left out is left as it is. With a limit on, the mode charges only while the **final import price** is at or under it, sun or not, and waits otherwise; an unknown price waits too. Turning it on needs a limit within -100 to 100 and a tariff (**400** naming the field otherwise; modes before it are kept). Applies from the next poll, to a running mode too, and is kept across restarts. |
| `GET`/`PUT /charging/low-tariff-only` | **Deprecated**, removed in the release after next: use `/charging/price-limit`. `true` turns the mode's price limit on at the tariff's low price (**400** when the tariff has no prices), `false` turns it off; reads `true` while a limit is on. |
| `GET /charging/settings` | **Minimum battery SOC**, **SOC resume margin** and **Min solar surplus** as the controller is using them now (`minBatterySocPercent`, `socResumeMarginPercent`, `minSolarSurplusWatts`): the runtime values, which start from configuration and follow a change made from the web UI, Home Assistant or the API. `/status` carries the same object as `settings`. |
| `PUT /charging/settings` | Change any of them; a field left out is left as it is. The same ranges as the web UI and the MQTT numbers: 0–100 %, 0–50 % and 0–20000 W. A value out of range is a 400 that lists every problem under `problems`, and nothing is written. Like the MQTT numbers, applies from the next poll, to a running mode too, and is kept across restarts. Writes no hardware. |
| `GET /charging/until-full` | Whether `forecasted` runs [until full](MODE_FORECASTED.md#until-full), and the session running with it (`session`: `since` and `day`), if any. `/status` carries the same session as `untilFull`. |
| `PUT /charging/until-full` | `{"untilFull": true}` or `false`. Starts nothing; applies from the next poll, to a running session too. |
| `GET /tariff` | The [grid tariff](CONFIGURATION.md#grid-tariff-the-tariff-section): the low and high stretches as far ahead as the provider knows, the rate now with its price and next change, and the currency. Each window and the rate now also carry `exportPricePerKwh`, the fixed export price (the window's own, or the rate's). `importPricing` says how import is priced. The rate now's `pricePerKwh` is always the whole price; with `spot`, that is the grid price plugin's price plus distribution, and null while the plugin has none. The windows' `pricePerKwh`, `lowPricePerKwh` and `highPricePerKwh` are the tariff's own prices: under `spot`, the distribution alone. `GET /grid-prices/timeline` has the whole price for every stretch. Empty with no tariff — which means no restriction, never "always low". With the `External` provider, `origin` names the program the windows came from and `receivedAt` says when. |
| `GET /tariff/providers` | The tariff providers this build has, and which one is selected. |
| `GET /tariff/settings` | The tariff settings as stored: the selection, the prices, how import and export are priced (`importPricing`, `exportPricing`: `fixed` or `spot`), the distribution for spot import (`distributionLowPerKwh`, `distributionHighPerKwh`), kept apart from the fixed import prices (`lowPricePerKwh`, `highPricePerKwh`), the fixed export prices (`exportLowPricePerKwh`, `exportHighPricePerKwh`), and each provider's own settings by key. |
| `PUT /tariff/settings` | Store them, applied at once. Held to the same rules as Settings: a 400 lists every problem with its field and row under `problems`, and nothing is written. If `importPricing` is left out, the stored import pricing and distribution are kept; if it is given, the distribution is taken as sent, and a `null` clears one. If `exportPricing` is left out, the stored export pricing and export prices are all kept. If it is given, the export prices are taken as sent, and a `null` clears one. Writes no hardware. |
| `GET /providers` | The [external data providers](WRITING_A_PLUGIN.md): each kind (`tariff`, `solar-forecast`, `vehicle`), whether it is on, whether a provider is connected and since when, when its data last arrived, why its last data was refused, whether it answered Gleanvolt's last request, and whether it said it needs the owner (`needsOwner`). Tokens are made on Settings, not here. |

**Ranges are bounded** by `Api:MaxQueryRange` and `Api:MaxSessions`. **Staleness is reported**:
`/vehicle` carries `ageSeconds` and `stale` beside the state of charge, because a car's reading often
arrives hours late.

## The forecast

`GET /forecast` returns **two whole local days**, elapsed periods included, and every figure in it
comes from the same forecast: the periods on a date add up to that day's `expectedWh`, and
`peakPowerWatts` is the peak of the periods beside it.

**`days`** is a block per local day, with the four figures the Overview's forecast table shows:

```jsonc
"days": [
  { "date": "2026-09-23", "expectedWh": 24800, "lowWh": 18100, "highWh": 31400,
    "peakWatts": 6200, "complete": false, "heldFrom": "2026-09-23T10:30:00+02:00" },
  { "date": "2026-09-24", "expectedWh": 17400, "lowWh": 9600, "highWh": 26100,
    "peakWatts": 4300, "complete": true, "heldFrom": null }
]
```

`lowWh` and `highWh` (p10 and p90) say how sure the day is.

**Read `complete` before treating a day's periods as the whole day.** A controller started at 10:44 has
nothing for today before then; `heldFrom` says where the day's periods begin. A day nothing is held for
is **absent from `days`**, not zeroes. `todayRemainingWh` is the one figure that is not a whole day.

## Quoting a plan without starting one

```bash
curl -sS -X POST http://gleanvolt.local:8090/api/v1/plans/targeted/preview \
  -H "Authorization: Bearer $API_KEY" -H 'content-type: application/json' \
  -d '{"targetSocPercent": 80, "departBy": "2026-08-24T07:00:00+02:00", "priority": "cheapest"}'
```

It returns the same plan the running mode would report — the strategy, the pace the charger must
hold, the solar and grid shares, the forecast surplus in the window, when the import would start,
what will actually arrive and, when it cannot be met, how far short and the departure that *would*
have covered it. Ask in `energyWh` instead of `targetSocPercent` on an installation with no vehicle
feed. The checks and conversions are the same as the web form's, so a quote and the charge started
from it agree.

The preview **sets no request, selects no mode and writes to no device**, and does not disturb a plan
already running — so *"what does 80% by seven cost, and would leaving at eight make it free?"* is a few
calls and no hardware writes. Under `justInTime` the response also carries the same request priced as
cheaply as possible, so the difference in `gridEnergyWh` is what holding the last stretch back costs.

## Editing a quoted plan, and charging to it

Every quote carries an **`editable`** object: the parts of the plan you may change, in the shape you
send back.

```jsonc
"editable": {
  "planId": "…",                     // advisory; see below
  "notBefore": null,                 // the charger may not run before this
  "notAfter": null,                  // ...nor after it
  "forbiddenWindows": null,          // stretches that must stay idle
  "maxGridEnergyWh": null,           // the most that may be bought
  "priceLimit": null                 // {"enabled": true, "maxPricePerKwh": 2.10}: charge only at or under it
}
```

Change a field, put the whole thing back under `editable`, and either **quote it again** (the same
preview endpoint) or **charge to it**:

```bash
curl -sS -X POST http://gleanvolt.local:8090/api/v1/charging/start/targeted   -H "Authorization: Bearer $API_KEY" -H 'content-type: application/json'   -d '{"energyWh": 22000, "departBy": "2026-08-27T07:00:00+02:00",
       "editable": {"notBefore": "2026-08-27T02:00:00+02:00", "maxGridEnergyWh": 8000}}'
```

The preview and the start take the **same body**, so what you quote is what you commit to — the limits
included. Sending an unedited quote straight back is a no-op: you get the plan you were shown.

**You edit limits, not a schedule.** The plan is rebuilt on every poll from the refreshed forecast and
what has been delivered, so a sunnier afternoon than forecast still shrinks the grid block. The window
is yours; what happens inside it is the forecast's to decide.

- **A limit may reduce what is delivered. It may never make the plan lie about what will be.** Anything
  a limit puts out of reach comes back as `shortfallWh`, exactly as a departure that is too close
  already does. `maxGridEnergyWh: 0` is a real value and means *sun only* — the request is met from the
  roof or not at all, and the rest is reported rather than quietly imported.
- **`priceLimit`** waits through every stretch whose final import price is above `maxPricePerKwh`, or
  unknown, as `fastNoBattery` does with its limit, and the plan counts only on stretches under it. The
  limit is one value for every mode (`/charging/price-limit`): a running request carries only its
  `enabled` and compares with that value at every replan. A start sent with its own `maxPricePerKwh` makes
  it that value, and a preview sent with one plans with it and sets nothing, so the quote is what the start
  does (#561). On with no value anywhere is the tariff's low price, read when the plan is built. A limit
  outside -100 to 100 is a 400. Sent with `maxGridEnergyWh: 0`, sun only wins and this comes back `null`. The older
  `lowTariffOnly: true` is deprecated: it means `priceLimit` on at the tariff's low price, and is
  ignored when `priceLimit` is sent.
- **Only the impossible is refused.** Limits leaving the charger no time at all to run are a 400 with
  the reason, before anything starts. Limits that merely make the request *partial* are accepted —
  "buy at most 8 kWh and I'll take what that gets me" is a legitimate thing to ask for.
- **`planId` is advisory.** Send it back and the response's `forecastMovedSinceQuote` says whether the
  forecast has been refreshed since you were shown that plan. Nothing is stored server-side, nothing
  expires, and a start never fails because of it.
- **The limits follow the request's rules**: cleared by `/charging/stop`, and resumed with it after a restart.

`POST /charging/start` with `mode: "targeted"` accepts the same `editable` inside its `target`.

## Starting one

```bash
curl -sS -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H 'content-type: application/json' \
  -d '{"mode": "targeted", "target": {"energyWh": 22000, "departBy": "2026-08-24T07:00:00+02:00"}}'
```

One call does what one button does: the charger's Fast use-mode is written, then the mode is selected.
For `targeted` the request is set first, and dropped again if the charger refuses.

`fastNoBattery` takes an optional `fast` on the same terms — set first, dropped if the charger
refuses. It says **when to stop**, not how to charge:

```bash
# 20 kWh, flat out, then stop.
-d '{"mode": "fastNoBattery", "fast": {"basis": "energy", "energyWh": 20000}}'

# To 60% of the pack, converted once, here.
-d '{"mode": "fastNoBattery", "fast": {"basis": "soc", "targetSocPercent": 60}}'

# Until the car says stop -- the default, and what omitting "fast" entirely means.
-d '{"mode": "fastNoBattery"}'
```

Add `departBy` and the charge is deferred instead — it starts as late as it can and still finish in
time:

```bash
-d '{"mode": "fastNoBattery", "fast": {"basis": "soc", "targetSocPercent": 90,
     "departBy": "2026-08-27T07:00:00+02:00"}}'
```

An amount that cannot be honoured is a **400 with the reason** — a battery target on an installation
with no configured pack capacity, no reading from the car, a car already past the figure asked
for, a departure in the past or beyond the horizon, or a departure with `full` and so nothing to time
— and nothing is started. Progress comes back on the status as `fastCharge`, with the schedule under
`fastCharge.schedule`, and a `full` start clears any amount left standing from an earlier charge.

Every action returns what it did *and the controller's state afterwards*. A refused hardware write is
**200 with `succeeded: false`** and a message, not an HTTP error — the controller is in the state it
was in before. Read the flag, not the status code.

`PUT /battery-hold` is refused with 409 when `BatteryHold:Enabled` is false. `batteryHold.active` is
**what was last written to the inverter, not a read-back**, so judge whether a hold is in force by
`batteryPowerWatts`.

## Grid export

Where the inverter supports it, Gleanvolt can switch grid export by the export spot price, through the inverter's
export limit: 0 below the minimum price (or with no price for now), the maximum export power
(`maximumExportPowerKw`) at or above it. That is all **Enable export control** does, and the API does what the
Grid export tab does, nothing more: there is no command to switch export on or off. Everything here applies at
the next poll, within one poll interval, and **if Gleanvolt is stopped or uninstalled while it has export off, the
inverter's export limit stays at 0**: disable export control first and wait for the next poll.

| Endpoint | Does |
|---|---|
| `GET /grid-export` | `enabled`, `exportOn` (null while disabled), `reason` (`disabled`, `priceAtOrAboveMinimum`, `priceBelowMinimum`, `noPrice`, `inverterAtZero`, or `mayStillBeOff` while disabled with the 0 Gleanvolt set not yet written back), the export price now (`pricePerKwh`), `minimumPricePerKwh`, `currency`, `since`, `lastWriteError`, `maximumExportPowerKw` (the maximum export power; null until it is saved or read from the inverter), `inverterLimitKw` (the inverter's real export limit as read at the last poll, also while export control is disabled and in dry run; null when it could not be read), and whether it is `supported`, a `dryRun` and has a `priceFeedConfigured`. 503 until the first poll completes. |
| `PUT /grid-export/settings` | `{"enabled": true, "dryRun": false, "minimumPricePerKwh": 0.8, "priceBasis": "final", "maximumExportPowerKw": 7.5}`; a field left out is left as it is, all five left out is a 400. `priceBasis` is the export price the minimum is compared with: `final` (what a kWh sold earns; the default) or `spot` (the market price; prices stored before spot prices were kept have none and count as no price). `spot` is a 400 while the tariff prices export itself (fixed export prices have no spot price); the status's `priceBasis` says which is in force. `enabled` and `dryRun` are the switches on the Grid export tab: the configuration's `GridExport:Enabled`/`GridExport:DryRun` only seed them, and once set the setting is kept. Enabling needs an export price, a grid price plugin or fixed export prices on the tariff (**400** without one). Disabling is always allowed; if Gleanvolt has export off then, the maximum export power is written back at the next poll (in dry run nothing is written, and the status reports `reason` `mayStillBeOff` until dry run is off). The minimum must be within -100 to 100 per kWh and can be set any time. `maximumExportPowerKw` is the inverter's export limit and can be set **only while export control is disabled** (**409** while it is enabled): it is **written to the inverter** at the next poll, like setting it in the SolaX app. Only dry run stops the write: the value is kept and written once dry run is off. A limit changed in the SolaX app is taken over as the new maximum. It must be from 0.1 kW up to the inverter's capacity (`Pv:InverterCapacityKw`) when set, else 655.35 kW, or it is a 400. If Gleanvolt, switching export on, finds the inverter's export limit at 0 with no maximum known, the status reports `reason` `inverterAtZero`: disable, set `maximumExportPowerKw`, enable. The fields are applied in the order `enabled: false`, `dryRun`, the minimum, `priceBasis`, the maximum, `enabled: true`, so one request can disable and set the maximum, or set the maximum and enable. A refused field stops the request, and the fields applied before it are kept. |

Each answers 200 with the status as it stands (the change itself lands at the next poll), or 204 when no
poll has published one yet.

## What it does not do

- **Stop the service.** That is done from the web UI, or from Home Assistant over MQTT.
- **Write raw Modbus registers.**
- **TLS, users, per-key scopes or rate limiting.** It is a LAN appliance with shared keys, like the web
  UI.
- **Serve a Swagger or Scalar viewer.** Use the document with a tool of your choice, or `curl`.

## Changes that can break a client

Most changes only add: a new field, a new endpoint. These changed or removed something a client may
read, newest first.

- **Grid prices, step 4:** low tariff only became a **price limit**. `/charging/low-tariff-only`, the
  Targeted `editable.lowTariffOnly` and the status's `lowTariff` still work and are deprecated, to be removed
  in the release after next. Two things behave differently: `PUT /charging/low-tariff-only` with `true` is a
  400 when the tariff has no prices (it was accepted and ignored), and a mode with a limit and no known
  price **waits** (low tariff only charged at any hour with no tariff, `lowTariff.ignored`, which is now
  always `false`).

- **#477:** `vehicleSource.source` in `GET /status` is only ever `external` now (or `vehicleSource` is
  `null`): the built-in car feeds are gone, and with them `vw-website`, `skoda` and `vw-group`. An installation
  that used one reads its car from the matching car plugin. `vehicleSource.name` is the plugin's name
  ("Volkswagen", "MyŠkoda", "VW Group Data Act") rather than "volkswagen.de" or "MyŠkoda". `health` is the
  plugin's: `needsOwner` when the plugin says its login needs you.
- **#425:** `weatherSource` in `GET /health` no longer says `openWeather`: the built-in OpenWeatherMap
  integration is gone, and an installation that used it reports `external`, with the weather from the
  OpenWeather plugin. A client that matched on `openWeather` should treat `external` as "on".
- **#424:** the weather figures in `GET /forecast?weather=true` (`temperatureCelsius`, `pressurePascals`,
  `humidityPercent`, `cloudsPercent`) may be `null`: an external provider may leave them out.
