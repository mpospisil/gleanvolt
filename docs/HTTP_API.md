# HTTP API

Everything the controller can see, and the actions the web UI has, for **programs rather than people**: a
script, a dashboard, the [Home Assistant integration](HOME_ASSISTANT.md#the-gleanvolt-integration), or an
MCP server that lets an LLM answer questions about the installation and act on it. The API adds nothing
the web UI can't do.

This page is the reference for **Gleanvolt 1.5**: every endpoint, what to send, and what comes back.
[Calling the API](#calling-the-api) covers what every call has in common.

For tools and client generators there is an [OpenAPI](https://www.openapis.org/) document:
[openapi.json](https://mpospisil.github.io/gleanvolt/latest/openapi.json). Your own installation serves
the one for its exact version at `/api/v1/openapi.json`, without a key.

## Endpoints

An endpoint that writes to a device says so in its description.

Every path starts with `/api/v1`.

**Installation and status**

| Call | What it does |
|---|---|
| `GET /` | [List the operations](#list-the-operations) |
| `GET /site` | [Describe the installation](#describe-the-installation) |
| `GET /status` | [Read the status](#read-the-status) |
| `GET /health` | [Check the health](#check-the-health) |

**Charging**

| Call | What it does |
|---|---|
| `POST /charging/start` | [Start charging](#start-charging) |
| `POST /charging/stop` | [Stop charging](#stop-charging) |
| `GET /charging/settings` | [Read the charging settings](#read-the-charging-settings) |
| `PUT /charging/settings` | [Change the charging settings](#change-the-charging-settings) |
| `GET /charging/price-limit` | [Read the price limit](#read-the-price-limit) |
| `PUT /charging/price-limit` | [Change the price limit](#change-the-price-limit) |
| `GET /charging/until-full` | [Read until full](#read-until-full) |
| `PUT /charging/until-full` | [Change until full](#change-until-full) |

**Targeted charging**

| Call | What it does |
|---|---|
| `POST /plans/targeted/preview` | [Preview a targeted charge](#preview-a-targeted-charge) |
| `POST /charging/start/targeted` | [Start a targeted charge](#start-a-targeted-charge) |

**Battery hold**

| Call | What it does |
|---|---|
| `PUT /battery-hold` | [Hold the home battery](#hold-the-home-battery) |

**Grid export**

| Call | What it does |
|---|---|
| `GET /grid-export` | [Read the grid export status](#read-the-grid-export-status) |
| `PUT /grid-export/settings` | [Change the grid export settings](#change-the-grid-export-settings) |

**Energy history and charging sessions**

| Call | What it does |
|---|---|
| `GET /energy/intervals` | [Read the energy history](#read-the-energy-history) |
| `GET /energy/days/{date}` | [Read one day's energy](#read-one-days-energy) |
| `GET /sessions` | [List charging sessions](#list-charging-sessions) |
| `GET /sessions/{id}` | [Read one session](#read-one-session) |

**Forecast and car**

| Call | What it does |
|---|---|
| `GET /forecast` | [Read the solar forecast](#read-the-solar-forecast) |
| `GET /vehicle` | [Read the car](#read-the-car) |

**Prices and tariff**

| Call | What it does |
|---|---|
| `GET /grid-prices` | [Read the grid prices](#read-the-grid-prices) |
| `GET /grid-prices/timeline` | [Read the price timeline](#read-the-price-timeline) |
| `GET /tariff` | [Read the tariff](#read-the-tariff) |
| `GET /tariff/providers` | [List the tariff providers](#list-the-tariff-providers) |
| `GET /tariff/settings` | [Read the tariff settings](#read-the-tariff-settings) |
| `PUT /tariff/settings` | [Change the tariff settings](#change-the-tariff-settings) |

**Plugins**

| Call | What it does |
|---|---|
| `GET /providers` | [List the external providers](#list-the-external-providers) |

**Deprecated endpoints**

| Call | What it does |
|---|---|
| `GET /export-prices` | [Read the export prices](#read-the-export-prices) |
| `GET /charging/low-tariff-only` | [Read low tariff only](#read-low-tariff-only) |
| `PUT /charging/low-tariff-only` | [Change low tariff only](#change-low-tariff-only) |

## Calling the API

### Switch it on

**The API is off by default**, because some of its endpoints write to hardware. It shares the web UI's
port (8090).

**In the web UI**, open **Settings → Integrations → API access**: switch it on, type the client's name,
and **Create key** makes a random key and keeps it in the secret store. The API can't be switched on
without a key. **Restart** on **Settings → System** applies it.

**Optionally, in configuration.** A key saved in the web UI wins over one with the same name here:

```bash
Api__Enabled=true
Api__Keys__claude-mcp=<a secret; e.g. from openssl rand -hex 32>
```

| Setting | Default | Meaning |
|---|---|---|
| `Api:Enabled` | `false` | Master switch. While it is false no route exists and no OpenAPI document is served. |
| `Api:Keys` | *(empty)* | The keys that may call the API, as `name → secret`. Enabled with none, the service doesn't start. |
| `Api:MaxQueryRange` | `31.00:00:00` | The widest range one query may ask for. |
| `Api:MaxSessions` | `500` | The most sessions one listing may return. |

### Send the key

Send the key as a bearer token with every call. The examples on this page read it from `$API_KEY`:

```bash
API_KEY=<your key>
```

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/status
```

Replace `gleanvolt.local:8090` with your installation's address. **Settings → Integrations** shows it, with
this command ready to copy.

Two addresses need no key: [`/api/v1/`](#list-the-operations) and `/api/v1/openapi.json`. Any other call
without a valid key is refused:

```bash
curl http://gleanvolt.local:8090/api/v1/status
```

<!-- response: 401 -->
```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.2",
  "title": "Unauthorized",
  "status": 401,
  "detail": "No API key. Present one as 'Authorization: Bearer <key>'."
}
```

- **Treat a key like a password.** It can start and stop the charger.
- **Give each client its own key.** The key's name is what the log and the charging session record: a key
  named `claude-mcp` gives *"API (claude-mcp) started Targeted"*. The Home Assistant integration expects a
  key named `home-assistant`.

### Send data

`POST` and `PUT` calls with a body take JSON and need the header `Content-Type: application/json`. Names are
in `camelCase`. In a `PUT` that changes settings, a field you leave out stays as it is, unless its table says
otherwise.

A `+` in a query string means a space, so write the offset of a timestamp as `%2B02:00`:
`?from=2026-06-15T10:00:00%2B02:00`.

### Units and formats

| What | How it is given |
|---|---|
| Power | watts, `…Watts`. The grid export endpoints use kilowatts, `…Kw`. |
| Energy | watt-hours, `…Wh`. So 22 kWh is `22000`. |
| Prices | per kWh, `…PerKwh`, in the installation's currency. They may be negative. |
| Percentages | 0–100, `…Percent` |
| Durations | seconds, `…Seconds` |
| Distance, pressure | metres, `…Metres`; pascals, `…Pascals` |
| Date and time | ISO 8601 with an offset: `2026-06-16T07:00:00+02:00` |
| Date | `2026-06-15`, a day in the installation's own time zone |
| Fixed values | names in `camelCase`, such as `fastNoBattery` |

`null` means *not known* or *doesn't apply*. It never means zero.

A **poll** is one round of the controller: it reads the devices, decides, and writes what it has to. There is one
every 5 seconds by default (`Controller:PollIntervalSeconds`).

**Signs:** `gridPowerWatts` is positive for import and negative for export. `batteryPowerWatts` is positive
while the home battery charges and negative while it discharges.

### Errors

An error has an HTTP status of 400 or more and a JSON body (`application/problem+json`) with the reason in
`detail`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Bad request",
  "status": 400,
  "detail": "The departure time is in the past."
}
```

| Status | Meaning |
|---|---|
| `400` | The request can't be used. `detail` says why. Where several fields can be wrong at once, `problems` lists them all. Nothing was changed, unless the endpoint says otherwise. A body that can't be read as JSON, or a value of the wrong type, is also a 400, but without a body. |
| `401` | The key is missing or wrong. |
| `404` | There is nothing with that id, or the API is switched off. |
| `409` | The request is fine, but it conflicts with the current state. |
| `415` | A body was sent without `Content-Type: application/json`. |
| `503` | The data isn't there. Either nothing has been read from the devices since the start, so try again shortly, or a history database can't be read or is switched off, which trying again doesn't change. |

**A device that refuses a command is not an HTTP error.** The endpoints that start and stop charging then
answer `200` with `"succeeded": false` and the reason in `message`. Check `succeeded`, not only the status:

- **After a failed start** the mode is still the one from before. A Targeted request or Fast amount set earlier
  may be gone: see [Start charging](#start-charging).
- **After a failed stop** the mode is `off`, but **the car may still be charging**: see
  [Stop charging](#stop-charging).

## Installation and status

### List the operations

`GET /api/v1/`

What this is, and every operation this build serves. **Needs no key.**

**Request**

```bash
curl http://gleanvolt.local:8090/api/v1/
```

The response, with two of its operations:

**Response** `200`

<!-- response: 200 -->
```json
{
  "name": "Gleanvolt",
  "version": "v1",
  "build": "1.5.0",
  "documentation": "/api/v1/openapi.json",
  "authentication": "Every endpoint below needs a key from Api:Keys, presented as 'Authorization: Bearer <key>'. This index and the OpenAPI document do not.",
  "operations": [
    {
      "method": "GET",
      "path": "/api/v1/status",
      "summary": "The live state of the site"
    },
    {
      "method": "POST",
      "path": "/api/v1/charging/stop",
      "summary": "Stop controlled charging"
    }
  ]
}
```

**Response fields**

<!-- fields: ApiIndexResponse -->
| Field | Type | Meaning |
|---|---|---|
| `name` | string | The product's name |
| `version` | string | The API's version, as in its path |
| `build` | string | The version of Gleanvolt that is running |
| `documentation` | string | Where the OpenAPI document is |
| `authentication` | string | How to send the key |
| `operations` | list of [operation](#operation) | Every operation, sorted by path |

#### Operation

<!-- fields: ApiOperationResponse -->
| Field | Type | Meaning |
|---|---|---|
| `method` | string | The HTTP method |
| `path` | string | The path |
| `summary` | string or `null` | What it does, in one line |

### Describe the installation

`GET /api/v1/site`

Which installation this is: its name, place, solar array and inverter. If a program talks to more than one
installation, call this first, because the other endpoints don't say which one is answering. The charger is
not here: it belongs to its plugin.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/site
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "id": "home-roof",
  "name": "Home",
  "address": "Example Street 1",
  "latitude": 50.0,
  "longitude": 14.5,
  "azimuthDegrees": 172,
  "tiltDegrees": 35,
  "peakPowerWatts": 9200,
  "inverterCapacityWatts": 8000,
  "lossFactor": 0.9,
  "installDate": "2024-05-01",
  "inverter": {
    "id": "Inverter",
    "name": "",
    "model": "SolaX X3-HYB-G4 PRO",
    "host": "192.168.1.10",
    "port": 502,
    "unitId": 1
  },
  "inverterDriver": "solax"
}
```

**Response fields**

<!-- fields: SiteResponse -->
| Field | Type | Meaning |
|---|---|---|
| `id` | string | The installation's stable id; empty when it has none |
| `name` | string | Its name; the id when it has none |
| `address` | string | The postal address, for display; may be empty |
| `latitude` | number or `null` | Latitude in degrees. `null` when not entered, always together with `longitude` |
| `longitude` | number or `null` | Longitude in degrees |
| `azimuthDegrees` | number or `null` | The direction the panels face: 0 north, 90 east, 180 south |
| `tiltDegrees` | number or `null` | The panels' tilt: 0 flat, 90 vertical |
| `peakPowerWatts` | number or `null` | The array's peak power |
| `inverterCapacityWatts` | number or `null` | The inverter's AC capacity |
| `lossFactor` | number or `null` | The share of the panels' output that reaches the meter, above 0 and up to 1 |
| `installDate` | date or `null` | When it was commissioned |
| `inverter` | [inverter](#inverter) | The inverter |
| `inverterDriver` | string | The driver that reads the inverter, as its plugin names it; empty until an inverter plugin has connected |

#### Inverter

<!-- fields: SiteDeviceResponse -->
| Field | Type | Meaning |
|---|---|---|
| `id` | string | Its id within the installation |
| `name` | string | Its name, or empty |
| `model` | string | The model, as its plugin describes it |
| `host` | string | Its host name or IP address |
| `port` | integer | Its Modbus TCP port |
| `unitId` | integer | Its Modbus unit id |

### Read the status

`GET /api/v1/status`

What the controller is doing now: the charging mode, the power flows, the home battery, the car and the
running plan. The figures are from the last completed poll, so check `timestamp` first.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/status
```

A Targeted charge is running on solar power:

**Response** `200`

<!-- response: 200 -->
```json
{
  "timestamp": "2026-06-15T10:00:00+02:00",
  "mode": "targeted",
  "state": "charging",
  "dryRun": false,
  "holdingControl": true,
  "solarPowerWatts": 6200,
  "forecastSolarPowerWatts": 6000,
  "gridPowerWatts": -360,
  "batteryPowerWatts": 1200,
  "batterySocPercent": 78,
  "evChargerPowerWatts": 4140,
  "evChargingCurrentAmps": 6,
  "targetCurrentAmps": 6,
  "activeCurrentAmps": 6,
  "surplusWatts": 5700,
  "chargerStatus": "charging",
  "carConnected": true,
  "sessionEnergyWh": 2860,
  "loanPowerWatts": 0,
  "loanedTodayWh": 0,
  "tomorrowForecastWh": 31000,
  "batteryHold": {
    "enabled": true,
    "requested": false,
    "active": false,
    "targetWatts": null
  },
  "dayPlan": null,
  "targetedPlan": {
    "strategy": "solarPlusGrid",
    "now": "2026-06-15T10:00:00+02:00",
    "departBy": "2026-06-16T07:00:00+02:00",
    "deadline": "2026-06-16T06:45:00+02:00",
    "requiredEnergyWh": 22000,
    "deliveredEnergyWh": 2860,
    "remainingEnergyWh": 19140,
    "solarEnergyWh": 15000,
    "forecastSurplusWh": 15000,
    "requiredPaceWatts": 922,
    "gridEnergyWh": 4140,
    "ceilingEnergyWh": 228250,
    "expectedEnergyWh": 19140,
    "shortfallWh": 0,
    "gridStart": "2026-06-15T12:00:00+02:00",
    "feasibleDeparture": null,
    "socFloorPercent": 55,
    "batteryToFullWh": 2200,
    "tailEnergyWh": 0,
    "holdUntil": null,
    "forecastAsOf": "2026-06-15T09:30:00+02:00",
    "isUsable": true,
    "reason": "19.1kWh by Tue 07:00: 15.0kWh from sun, 4.1kWh from the grid starting 12:00.",
    "blocks": [
      {
        "start": "2026-06-15T10:00:00+02:00",
        "end": "2026-06-15T13:00:00+02:00",
        "source": "solar",
        "powerWatts": 5000,
        "energyWh": 15000
      },
      {
        "start": "2026-06-15T12:00:00+02:00",
        "end": "2026-06-15T13:00:00+02:00",
        "source": "grid",
        "powerWatts": 4140,
        "energyWh": 4140
      }
    ]
  },
  "fastCharge": null,
  "lowTariff": null,
  "untilFull": null,
  "forecast": {
    "source": "solcast",
    "name": "Solcast",
    "issuedAt": "2026-06-15T09:30:00+02:00",
    "receivedAt": "2026-06-15T09:30:00+02:00"
  },
  "vehicleSource": {
    "source": "external",
    "name": "Volkswagen",
    "health": "ok"
  },
  "settings": {
    "minBatterySocPercent": 20,
    "socResumeMarginPercent": 5,
    "minSolarSurplusWatts": 1400
  },
  "chargerAvailable": true,
  "chargerState": "available",
  "chargerReason": null,
  "suspendedSince": null,
  "priceLimit": null
}
```

**Response fields**

<!-- fields: StatusResponse -->
| Field | Type | Meaning |
|---|---|---|
| `timestamp` | date-time | When the poll behind these figures completed |
| `mode` | [charging mode](#charging-mode) | The selected charging mode |
| `state` | [control state](#control-state) | What charge control is doing |
| `dryRun` | boolean | `true` when it only decides and logs, and writes nothing to the charger |
| `holdingControl` | boolean | Whether Gleanvolt is driving the charger now |
| `solarPowerWatts` | number | Solar production |
| `forecastSolarPowerWatts` | number | What the forecast expected for this moment; 0 when no forecast covers it |
| `gridPowerWatts` | number | Grid power: positive is import, negative is export |
| `batteryPowerWatts` | number | Home battery power: positive is charging, negative is discharging |
| `batterySocPercent` | number | The home battery's level (not the car's) |
| `evChargerPowerWatts` | number | What the car charger draws |
| `evChargingCurrentAmps` | integer | The charging current, worked out from that power |
| `targetCurrentAmps` | integer or `null` | The current Gleanvolt wants; `null` when it isn't charging |
| `activeCurrentAmps` | integer or `null` | The charger's current setting, as read back from it |
| `surplusWatts` | number or `null` | The averaged solar surplus used for decisions; `null` when not charging from solar |
| `chargerStatus` | [charger status](#charger-status) | The charger's own status |
| `carConnected` | boolean | Whether a car is plugged in, as the charger sees it |
| `sessionEnergyWh` | number | Energy delivered to the car in this session |
| `loanPowerWatts` | number | How much of the charging power the home battery is lending |
| `loanedTodayWh` | number | Energy the home battery has lent today |
| `tomorrowForecastWh` | number or `null` | Tomorrow's forecast production |
| `batteryHold` | [battery hold status](#battery-hold-status) | The battery discharge hold |
| `dayPlan` | [day plan](#day-plan) or `null` | The day plan, while a mode uses one |
| `targetedPlan` | [targeted plan](#targeted-plan) or `null` | The Targeted plan, while that mode is running |
| `fastCharge` | [fast charge](#fast-charge) or `null` | The amount set for a Fast charge and its progress, while that mode is running; `null` without an amount |
| `lowTariff` | [low tariff status](#low-tariff-status) or `null` | **Deprecated**: read `priceLimit` |
| `untilFull` | [until full session](#until-full-session) or `null` | The *until full* session of `forecasted`; `null` when none is running |
| `forecast` | [forecast source](#forecast-source) or `null` | Where the solar forecast came from; `null` with no forecast |
| `vehicleSource` | [car source](#car-source) or `null` | Where the car's readings come from; `null` when nothing reads the car |
| `settings` | [charging settings](#charging-settings) or `null` | The day-to-day numbers, the same object as [`GET /charging/settings`](#read-the-charging-settings) |
| `chargerAvailable` | boolean | Whether Gleanvolt can control the charger. `false` after it has been unavailable for longer than `ChargeControl:ChargerUnavailableAfter` (2 minutes). No mode can then be started (409), and a running one is suspended |
| `chargerState` | [charger availability](#charger-availability) | Why the charger is or isn't available |
| `chargerReason` | string or `null` | The reason in English; `null` while it is available |
| `suspendedSince` | date-time or `null` | When the running mode was suspended because of the charger. It resumes by itself when the charger is back |
| `priceLimit` | [price limit status](#price-limit-status) or `null` | What the price limit is doing for the running mode; `null` when it has none |

In the status that an action returns, `forecast`, `vehicleSource` and `settings` are always `null`. Read them
here.

#### Charging mode

<!-- values: ChargeControlMode -->
| Value | Meaning |
|---|---|
| `off` | Gleanvolt doesn't control the charger |
| `solar` | Charges from live solar surplus once the home battery is full |
| `forecasted` | Charges from solar, using the forecast so that the home battery is still full by the evening |
| `fastNoBattery` | Charges at full power from solar and the grid, without the home battery |
| `targeted` | Delivers a set amount by a set time, with as little from the grid as possible |
| `solarGrid` | Charges from solar and lets the grid help while the sun is strong enough |

#### Control state

<!-- values: ChargeControlState -->
| Value | Meaning |
|---|---|
| `disabled` | Charge control is off |
| `idle` | On, but the conditions to charge aren't met |
| `charging` | Driving the charger |
| `paused` | In control, but charging is paused |
| `suspended` | A mode is selected but the charger is unavailable. It resumes when the charger is back |

#### Charger status

<!-- values: EvChargerStatus -->
| Value | Meaning |
|---|---|
| `available` | Ready, no car plugged in |
| `preparing` | A car is plugged in, nothing flows yet |
| `charging` | Delivering energy |
| `finishing` | The session is closing |
| `faulted` | The charger reports a fault |
| `unavailable` | Out of service |
| `reserved` | Reserved for a user or a session |
| `suspendedEv` | **The car** stopped drawing, usually because it reached its own limit |
| `suspendedEvse` | **The charger** stopped delivering. Gleanvolt's own pause looks like this, so it doesn't mean the car is full |
| `update` | Updating its firmware |
| `cardActivation` | Waiting for a card |
| `startDelay` | Waiting for the charger's own timer |
| `chargePaused` | Paused at the charger. It doesn't mean the car is full |
| `stopping` | The session is stopping |
| `unknown` | The charger didn't answer. It says nothing about the car |

#### Charger availability

<!-- values: ChargerAvailabilityState -->
| Value | Meaning |
|---|---|
| `available` | The charger answers and its plugin is well |
| `noPlugin` | No charger plugin is connected |
| `needsOwner` | Only the owner can fix it: the plugin was refused, or asks for its owner |
| `error` | The charger can't be read, or its plugin reports an error |

#### Battery hold status

<!-- fields: BatteryHoldResponse -->
| Field | Type | Meaning |
|---|---|---|
| `enabled` | boolean | Whether the feature is on (`BatteryHold:Enabled`) |
| `requested` | boolean | Whether a hold has been asked for |
| `active` | boolean | Whether a hold was last **written** to the inverter. It is not read back, so judge a hold by `batteryPowerWatts` |
| `targetWatts` | number or `null` | The power commanded; `null` when nothing is held |

#### Targeted plan

<!-- fields: TargetedPlanResponse -->
| Field | Type | Meaning |
|---|---|---|
| `strategy` | [plan strategy](#plan-strategy) | What the plan has to do |
| `now` | date-time | The reading the plan is based on |
| `departBy` | date-time | The departure asked for |
| `deadline` | date-time | When the plan finishes: the departure less a safety margin |
| `requiredEnergyWh` | number | The energy asked for |
| `deliveredEnergyWh` | number | Delivered since the request was made; 0 in a preview |
| `remainingEnergyWh` | number | Still to deliver |
| `solarEnergyWh` | number | The part planned from solar alone. 0 doesn't mean no sun: see `forecastSurplusWh` |
| `forecastSurplusWh` | number | All the surplus forecast until the deadline, including sun too weak to charge from without help |
| `requiredPaceWatts` | number | The average power needed from now to the deadline |
| `gridEnergyWh` | number | The part planned from the grid; the real import may be lower |
| `ceilingEnergyWh` | number | The most the charger could deliver until the deadline |
| `expectedEnergyWh` | number | What will reach the car by the deadline |
| `shortfallWh` | number | How much of the request won't be delivered |
| `gridStart` | date-time or `null` | When the first grid block starts; `null` with none |
| `feasibleDeparture` | date-time or `null` | The departure that would have covered the request, when this one can't |
| `socFloorPercent` | number | The level the home battery is kept above while the car takes solar |
| `batteryToFullWh` | number | What the home battery needs to be full; reserved before the car gets any surplus |
| `tailEnergyWh` | number | The part held back until shortly before departure, with `justInTime` |
| `holdUntil` | date-time or `null` | When that part is released; `null` when nothing is held back |
| `forecastAsOf` | date-time or `null` | When the forecast was fetched; `null` without one |
| `isUsable` | boolean | Whether a usable forecast was available. Without one, the plan charges from the grid and still meets the target |
| `reason` | string | The plan in one sentence |
| `blocks` | list of [plan block](#plan-block) | The timeline, sorted by start. Solar and grid blocks may overlap |

#### Plan strategy

<!-- values: TargetedChargeStrategy -->
| Value | Meaning |
|---|---|
| `complete` | Everything has been delivered |
| `solar` | Forecast surplus covers the rest |
| `solarPlusGrid` | Solar covers part and the grid the rest |
| `maximum` | There isn't enough time: it charges at full power and still falls short |

#### Plan block

<!-- fields: TargetedBlockResponse -->
| Field | Type | Meaning |
|---|---|---|
| `start` | date-time | When the block starts |
| `end` | date-time | When it ends |
| `source` | [energy source](#energy-source) | Where the energy comes from |
| `powerWatts` | number | The planned power |
| `energyWh` | number | The energy it should deliver |

#### Energy source

<!-- values: TargetedChargeSource -->
| Value | Meaning |
|---|---|
| `solar` | Forecast surplus the home battery doesn't need |
| `grid` | Imported energy |

#### Day plan

<!-- fields: SolarDayPlanResponse -->
| Field | Type | Meaning |
|---|---|---|
| `remainingPvWh` | number | Solar production still expected today |
| `shoulderEnergyWh` | number | The part that comes while the sun is too weak to run the charger |
| `plateauEnergyWh` | number | The part that comes while it is strong enough |
| `plateauClaimedByBatteryWh` | number | How much of the strong part the home battery takes |
| `expectedHouseWh` | number | What the house should use for the rest of the day |
| `batteryToFullWh` | number | What the home battery needs to be full, losses included |
| `evBudgetWh` | number | What is left for the car today |
| `feasibleEvEnergyWh` | number | How much of that the charger can deliver in the time left |
| `requiredSocFloorPercent` | number | The level the home battery must stay above |
| `trajectorySocFloorPercent` | number | The same limit as it develops over the day |
| `spillWh` | number | Surplus the home battery has no room for |
| `loanHeadroomWh` | number | How much the home battery can lend now and still be refilled |
| `shortfallWh` | number | How much is missing to cover the house and fill the battery by the deadline |
| `biasFactor` | number | The learned correction of the forecast; 1.0 is none |
| `deadline` | date-time | When the home battery should be full |
| `forecastAsOf` | date-time or `null` | When the forecast was fetched; `null` without one |
| `isUsable` | boolean | Whether a usable forecast was available. If `false`, the mode follows live solar and ignores this plan |
| `reason` | string | The plan in one sentence |

#### Fast charge

<!-- fields: FastChargeResponse -->
| Field | Type | Meaning |
|---|---|---|
| `requiredEnergyWh` | number | The energy asked for |
| `deliveredEnergyWh` | number | Delivered since the amount was set |
| `remainingEnergyWh` | number | Still to deliver |
| `activatedAt` | date-time | When the amount was set |
| `targetSocPercent` | number or `null` | The car's level asked for, if it was asked that way |
| `vehicleSocPercentAtRequest` | number or `null` | The car's level when it was converted to energy |
| `departBy` | date-time or `null` | The departure, if one was given |
| `schedule` | [fast charge schedule](#fast-charge-schedule) or `null` | When the delayed charge starts. `null` without a departure, and in the answer to the start itself: it appears in the status after the next poll |

#### Fast charge schedule

<!-- fields: FastChargeScheduleResponse -->
| Field | Type | Meaning |
|---|---|---|
| `readyBy` | date-time | When the charge must be finished: the departure less a safety margin |
| `startNoLaterThan` | date-time | The latest start that still makes it; in the past when there is too little time |
| `durationSeconds` | number | How long the charge takes |
| `remainingEnergyWh` | number | Still to deliver |
| `chargePowerWatts` | number | The power this is worked out with |
| `powerObserved` | boolean | `true` when that power was measured at this car, `false` when it comes from the configuration |
| `shortfallEnergyWh` | number | What doesn't fit before `readyBy`. The charge runs anyway and delivers what it can |

#### Until full session

<!-- fields: UntilFullStatusResponse -->
| Field | Type | Meaning |
|---|---|---|
| `since` | date-time | When the session started |
| `day` | integer | Which day of the session this is, from 1 |

#### Forecast source

<!-- fields: ForecastOriginResponse -->
| Field | Type | Meaning |
|---|---|---|
| `source` | string | `solcast` or `external` |
| `name` | string | Its name, for display |
| `issuedAt` | date-time | When the forecast was made |
| `receivedAt` | date-time | When Gleanvolt received it |

#### Car source

<!-- fields: VehicleSourceResponse -->
| Field | Type | Meaning |
|---|---|---|
| `source` | string | `external`: a [car plugin](WRITING_A_PLUGIN.md#the-vehicle-kind) |
| `name` | string | The plugin's name |
| `health` | [car source health](#car-source-health) | Whether it can read the car now |

#### Car source health

<!-- values: VehicleSourceState -->
| Value | Meaning |
|---|---|
| `ok` | The last reading worked |
| `degraded` | It isn't working now, but keeps trying |
| `needsOwner` | Only the owner can fix it, for example by signing in again |

#### Price limit status

<!-- fields: PriceLimitStatusResponse -->
| Field | Type | Meaning |
|---|---|---|
| `waiting` | boolean | `true` while the mode waits for a lower price |
| `until` | date-time or `null` | When the price next falls to the limit, if known |
| `reason` | [waiting reason](#waiting-reason) or `null` | Why it waits; `null` when it doesn't |
| `pricePerKwh` | number or `null` | The import price now, if known |
| `limitPerKwh` | number or `null` | The limit; `null` with the reason `noLimit` |
| `knownUntil` | date-time or `null` | Where the known prices end |

#### Waiting reason

<!-- values: PriceGateReason -->
| Value | Meaning |
|---|---|
| `aboveLimit` | The import price is above the limit |
| `noPrice` | No import price is known for now |
| `noLimit` | Nothing to compare the price with: no limit is set and the tariff has no low price. After 1.5 |

#### Low tariff status

<!-- fields: LowTariffStatusResponse -->
| Field | Type | Meaning |
|---|---|---|
| `waiting` | boolean | **Deprecated**, like the whole object: read `priceLimit` |
| `until` | date-time or `null` | When the wait ends, if known |
| `ignored` | boolean | Always `false` |

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `503` | No poll has completed since the start |

### Check the health

`GET /api/v1/health`

Whether Gleanvolt is working and what it can see. This is the endpoint for monitoring: it answers 200 even
when the inverter can't be reached, so check `ok`.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/health
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "ok": true,
  "version": "1.5.0",
  "systemId": "home-roof",
  "systemName": "Home",
  "now": "2026-06-15T10:00:05+02:00",
  "timeZoneId": "Europe/Prague",
  "lastPollAt": "2026-06-15T10:00:00+02:00",
  "lastPollAgeSeconds": 5,
  "mode": "targeted",
  "dryRun": false,
  "forecastAvailable": true,
  "forecastRetrievedAt": "2026-06-15T09:30:00+02:00",
  "weatherConfigured": true,
  "weatherSource": "external",
  "vehicleAvailable": true,
  "vehicleAgeSeconds": 2400,
  "vehicleStale": false,
  "energyHistoryAvailable": true,
  "sessionHistoryAvailable": true,
  "secretStore": "owner-only files (0600) in the data directory"
}
```

**Response fields**

<!-- fields: HealthResponse -->
| Field | Type | Meaning |
|---|---|---|
| `ok` | boolean | Whether a poll has completed recently. If `false`, the figures in the status are old or missing |
| `version` | string | The version of Gleanvolt that is running |
| `systemId` | string | The installation's id |
| `systemName` | string | The installation's name |
| `now` | date-time | The controller's clock |
| `timeZoneId` | string | The time zone it works in |
| `lastPollAt` | date-time or `null` | When the last poll completed; `null` when none has |
| `lastPollAgeSeconds` | number or `null` | How long ago that was |
| `mode` | [charging mode](#charging-mode) or `null` | The selected mode; `null` before the first poll |
| `dryRun` | boolean or `null` | Whether charge control writes nothing to the charger; `null` before the first poll |
| `forecastAvailable` | boolean | Whether there is a usable solar forecast |
| `forecastRetrievedAt` | date-time or `null` | When it was fetched |
| `weatherConfigured` | boolean | Whether a weather source is selected |
| `weatherSource` | [weather source](#weather-source) | Where the weather comes from |
| `vehicleAvailable` | boolean | Whether the car has been read at all |
| `vehicleAgeSeconds` | number or `null` | How old that reading is |
| `vehicleStale` | boolean | Whether it is too old to use |
| `energyHistoryAvailable` | boolean | Whether the energy history database can be read |
| `sessionHistoryAvailable` | boolean | Whether the charging session database can be read |
| `secretStore` | string | What protects the saved secrets |

#### Weather source

<!-- values: WeatherSource -->
| Value | Meaning |
|---|---|
| `notProvided` | None |
| `external` | A weather plugin |

## Charging

### Start charging

`POST /api/v1/charging/start`

Starts a mode. It **writes to the charger**: it puts it into its Fast mode, then selects the charging mode. If
the charger refuses, or the inverter can't be read, `succeeded` is `false` and the mode stays as it was.

**Body**

<!-- fields: StartChargingRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `mode` | [charging mode](#charging-mode) | yes | The mode to start, any except `off` |
| `target` | [targeted charge](#targeted-charge) | with `targeted` | What to deliver and by when. Not allowed with another mode |
| `fast` | [fast charge amount](#fast-charge-amount) | no | How much to deliver, for `fastNoBattery` only. Left out, it charges until the car stops |

`target` is the same object as the body of [Preview a targeted charge](#preview-a-targeted-charge), where its
fields are listed.

#### Fast charge amount

<!-- fields: FastChargeLimitBody -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `basis` | [amount basis](#amount-basis) | no (`full`) | What the amount is. **Always send it with an amount:** without it, `energyWh` and `targetSocPercent` are ignored and the car charges until it stops |
| `energyWh` | number | with `energy` | The energy to deliver, measured at the charger |
| `targetSocPercent` | number | with `soc` | The car's level to stop at. It is converted to energy once, at the start |
| `departBy` | date-time | no | When the car has to be ready. The charge then starts as late as it can. Needs an amount, so not with `full` |

#### Amount basis

<!-- values: FastChargeBasis -->
| Value | Meaning |
|---|---|
| `full` | No amount: charge until the car stops |
| `energy` | An amount of energy |
| `soc` | The car's battery level. Needs the car's capacity in the settings and a recent reading from the car, by default at most 12 hours old (`Vehicle:MaxAge`) |

**Start Solar.** `forecasted` and `solarGrid` start the same way:

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"mode": "solar"}'
```

The response, with the status shortened:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "succeeded": true,
  "message": null,
  "target": null,
  "status": {
    "timestamp": "2026-06-15T10:00:00+02:00",
    "mode": "off",
    "state": "disabled",
    "carConnected": true
  },
  "fast": null,
  "forecastMovedSinceQuote": null
}
```

`status` is from the last completed poll, so it can still show the state before the start. Read
[the status](#read-the-status) after the next poll.

**Response fields**

<!-- fields: ControlActionResponse -->
| Field | Type | Meaning |
|---|---|---|
| `succeeded` | boolean | Whether it was done. `false` when the device refused, or the inverter can't be read. What is left then is described under [Start charging](#start-charging) and [Stop charging](#stop-charging) |
| `message` | string or `null` | Why it failed; `null` when it succeeded |
| `target` | [targeted request](#targeted-request) or `null` | The Targeted request now in force; `null` without one |
| `status` | [status](#read-the-status) or `null` | The whole [status](#read-the-status), from the last poll; `null` before the first poll |
| `fast` | [fast charge](#fast-charge) or `null` | The Fast charge amount now in force; `null` without one |
| `forecastMovedSinceQuote` | boolean or `null` | Whether the forecast has changed since the plan you were quoted. Only from [Start a targeted charge](#start-a-targeted-charge), and only when you sent its `planId`; otherwise `null` |

#### Targeted request

<!-- fields: TargetedRequestResponse -->
| Field | Type | Meaning |
|---|---|---|
| `requiredEnergyWh` | number | The energy asked for, at the charger |
| `departBy` | date-time | The departure |
| `activatedAt` | date-time | When the request was made |
| `targetSocPercent` | number or `null` | The car's level asked for, if it was asked that way |
| `vehicleSocPercentAtRequest` | number or `null` | The car's level when it was converted to energy |
| `priority` | [priority](#priority) | What the plan optimises |
| `tailEnergyWh` | number | The part held back until shortly before departure; 0 with `cheapest` |
| `restSocPercent` | number or `null` | The level the car waits at before that part |

**Start Fast, until the car stops:**

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"mode": "fastNoBattery"}'
```

**Start Fast, 20 kWh and stop:**

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"mode": "fastNoBattery", "fast": {"basis": "energy", "energyWh": 20000}}'
```

**Start Fast, until the car is at 60 %:**

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"mode": "fastNoBattery", "fast": {"basis": "soc", "targetSocPercent": 60}}'
```

**Start Fast, at 90 % by seven in the morning, starting as late as possible:**

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"mode": "fastNoBattery", "fast": {"basis": "soc", "targetSocPercent": 90,
       "departBy": "2026-06-16T07:00:00+02:00"}}'
```

**Start Targeted, 22 kWh by seven in the morning.** [Start a targeted charge](#start-a-targeted-charge) does the same
and is the better choice, because it also refuses limits that can't be met:

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"mode": "targeted", "target": {"energyWh": 22000, "departBy": "2026-06-16T07:00:00+02:00"}}'
```

- Follow a Fast charge in `fastCharge` in the status, and its delayed start in `fastCharge.schedule`.
- Starting Fast without an amount removes an amount left from an earlier charge.
- **A start that fails can still remove what was set before.** After `"succeeded": false` or a 409, the mode is
  unchanged, but a failed Fast start has removed the Fast amount and a failed Targeted start has removed the
  Targeted request. If such a charge was running, send its request again.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | `mode` is `off`; `target` or `fast` is sent with the wrong mode; `targeted` has no `target`; or the amount can't be used: no battery capacity set, no recent reading from the car, the car is already at that level, or the departure is in the past or too far ahead, by default more than 36 hours (`ChargeControl:Targeted:MaxHorizon`) |
| `409` | The charger is unavailable (`chargerAvailable` in the status) |

### Stop charging

`POST /api/v1/charging/stop`

Stops charging, selects the mode `off`, and removes the Targeted request with its limits and the Fast amount. It
**writes to the charger** and takes no body.

**If `succeeded` is `false`, the charger didn't accept the stop and the car may still be charging.** Gleanvolt has let
go of the charger all the same: the mode is `off`, and the request and the amount are gone. Send the stop again, or
stop the car at the charger.

**Request**

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/stop \
  -H "Authorization: Bearer $API_KEY"
```

The response is the same object as from [Start charging](#start-charging), here with the status shortened:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "succeeded": true,
  "message": null,
  "target": null,
  "status": {
    "timestamp": "2026-06-15T10:00:00+02:00",
    "mode": "targeted",
    "state": "charging"
  },
  "fast": null,
  "forecastMovedSinceQuote": null
}
```

### Read the charging settings

`GET /api/v1/charging/settings`

The three day-to-day numbers as the controller uses them now, wherever they were last changed: the web UI, Home
Assistant or the API.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/charging/settings
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "minBatterySocPercent": 20,
  "socResumeMarginPercent": 5,
  "minSolarSurplusWatts": 1400
}
```

#### Charging settings

<!-- fields: ChargingSettingsResponse -->
| Field | Type | Meaning |
|---|---|---|
| `minBatterySocPercent` | number | The level the home battery is kept above |
| `socResumeMarginPercent` | number | How far above that level the battery must recover before a paused charge resumes |
| `minSolarSurplusWatts` | number | The solar surplus `solarGrid` needs before the grid may help |

### Change the charging settings

`PUT /api/v1/charging/settings`

Changes any of the three. It applies from the next poll, also to a running mode, and is kept across restarts.

**Body**

<!-- fields: ChargingSettingsRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `minBatterySocPercent` | number | no | 0–100 |
| `socResumeMarginPercent` | number | no | 0–50 |
| `minSolarSurplusWatts` | number | no | 0–20000 |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/charging/settings \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"minBatterySocPercent": 30}'
```

The response has [all three settings](#read-the-charging-settings):

**Response** `200`

<!-- response: 200 -->
```json
{
  "minBatterySocPercent": 30,
  "socResumeMarginPercent": 5,
  "minSolarSurplusWatts": 1400
}
```

If any value is out of range, nothing is changed and `problems` lists each one:

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/charging/settings \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"minBatterySocPercent": 130}'
```

**Response** `400`

<!-- response: 400 -->
```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Settings not changed",
  "status": 400,
  "detail": "minBatterySocPercent: 130 is outside 0–100%.",
  "problems": [
    {
      "field": "minBatterySocPercent",
      "message": "130 is outside 0–100%."
    }
  ]
}
```

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | A value is out of range |

### Read the price limit

`GET /api/v1/charging/price-limit`

With the price limit on, a mode charges only while the import price is at or under the limit. There is **one
limit for all modes**. `fastNoBattery` and `solarGrid` each switch it on or off here; a Targeted charge switches
it on in [its own request](#limits-you-can-set).

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/charging/price-limit
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "maxPricePerKwh": 2.10,
  "fastNoBattery": {
    "enabled": false,
    "maxPricePerKwh": 2.10
  },
  "solarGrid": {
    "enabled": true,
    "maxPricePerKwh": 2.10
  },
  "lowTariffPricePerKwh": 2.10,
  "currency": "CZK"
}
```

**Response fields**

<!-- fields: ChargePriceLimitsResponse -->
| Field | Type | Meaning |
|---|---|---|
| `maxPricePerKwh` | number or `null` | The limit; `null` when none is set |
| `fastNoBattery` | [price limit switch](#price-limit-switch) | Whether `fastNoBattery` uses it |
| `solarGrid` | [price limit switch](#price-limit-switch) | Whether `solarGrid` uses it |
| `lowTariffPricePerKwh` | number or `null` | The tariff's low price. Set the limit to this value to charge only in low tariff. `null` when import isn't priced by the tariff alone (`spot`), or the tariff doesn't have both prices |
| `currency` | string | The currency of the prices |

#### Price limit switch

<!-- fields: ChargePriceLimitBody -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `enabled` | boolean | no (`false`) | Whether the limit applies. A switch sent without it is **off** |
| `maxPricePerKwh` | number | no | In a response, the shared limit. In a request to change the price limit it is **deprecated**: use the shared `maxPricePerKwh` |

### Change the price limit

`PUT /api/v1/charging/price-limit`

Sets the limit, and switches it on or off for each mode. It applies from the next poll, also to a running mode
and a running Targeted charge, and is kept across restarts.

**Body**

<!-- fields: ChargePriceLimitsRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `maxPricePerKwh` | number | no | The limit, from -100 to 100 |
| `clearMaxPricePerKwh` | boolean | no (`false`) | `true` removes the limit. Refused while a mode uses it |
| `fastNoBattery` | [price limit switch](#price-limit-switch) | no | Switches the limit for `fastNoBattery` |
| `solarGrid` | [price limit switch](#price-limit-switch) | no | Switches the limit for `solarGrid` |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/charging/price-limit \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"maxPricePerKwh": 1.80, "fastNoBattery": {"enabled": true}}'
```

The response is [the price limit](#read-the-price-limit) as it is now:

**Response** `200`

<!-- response: 200 -->
```json
{
  "maxPricePerKwh": 1.80,
  "fastNoBattery": {
    "enabled": true,
    "maxPricePerKwh": 1.80
  },
  "solarGrid": {
    "enabled": true,
    "maxPricePerKwh": 1.80
  },
  "lowTariffPricePerKwh": 2.10,
  "currency": "CZK"
}
```

- The price compared is the **final import price**: the tariff's, or the grid price plugin's plus distribution.
- The mode waits while the price is above the limit **or unknown**, whether the sun shines or not.
- Switching the limit on needs a limit and a tariff. Without a tariff the request is refused, but a
  `maxPricePerKwh` sent with it is already saved.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | The limit is out of range; a mode is switched on without a limit or a tariff; the limit is removed while a mode uses it, or removed and set at once; or the request gives different values |

### Read until full

`GET /api/v1/charging/until-full`

Whether `forecasted` runs [until the car is full](MODE_FORECASTED.md#until-full), over several days if needed.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/charging/until-full
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "untilFull": true,
  "session": {
    "since": "2026-06-14T09:12:00+02:00",
    "day": 2
  }
}
```

**Response fields**

<!-- fields: UntilFullResponse -->
| Field | Type | Meaning |
|---|---|---|
| `untilFull` | boolean | Whether the option is on |
| `session` | [until full session](#until-full-session) or `null` | The session running with it; `null` when there is none |

### Change until full

`PUT /api/v1/charging/until-full`

Switches the option on or off. It starts nothing, and applies from the next poll, also to a running session.

**Body**

<!-- fields: UntilFullRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `untilFull` | boolean | yes | `true` to run until the car is full, `false` to end with the day's sun. A body without it counts as `false` |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/charging/until-full \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"untilFull": true}'
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "untilFull": true,
  "session": null
}
```

## Targeted charging

A targeted charge delivers a set amount by a set time. You can preview the plan, set limits, and then start it:

1. [Preview](#preview-a-targeted-charge) the charge. The response has the plan and an `editable` object.
2. Change the [limits](#limits-you-can-set) in `editable` and preview again with it, as often as you like.
3. [Start](#start-a-targeted-charge) with the same body.

You set **limits, not a schedule**. The plan is rebuilt at every poll from the current forecast and what has been
delivered, so if the afternoon is sunnier than forecast, less is bought from the grid.

### Preview a targeted charge

`POST /api/v1/plans/targeted/preview`

Works out what a targeted charge would do. **It starts nothing, writes to no device** and doesn't disturb a
running plan, so you can call it as often as you like.

**Body:** a [targeted charge](#targeted-charge).

#### Targeted charge

<!-- fields: TargetedChargeRequestBody -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `energyWh` | number | this or `targetSocPercent` | The energy to deliver, measured at the charger |
| `targetSocPercent` | number | this or `energyWh` | The car's level to reach. Needs the car's capacity in the settings and a recent reading from the car (`canTargetSoc` is `true` and `stale` is `false` in [the car](#read-the-car)). It is converted to energy once, when the request is made |
| `departBy` | date-time | yes | When the car has to be ready |
| `priority` | [priority](#priority) | no (`cheapest`) | What to optimise |
| `restSocPercent` | number | no | With `justInTime`, the level the car waits at before the last part. Left out, the installation's setting |
| `editable` | [limits](#limits) | no | Limits for the plan |

#### Priority

<!-- values: TargetedChargePriority -->
| Value | Meaning |
|---|---|
| `cheapest` | As little from the grid as possible. The car is often ready well before the departure |
| `justInTime` | Holds the last part back so the car is ready shortly before the departure, and doesn't stand full all night. It may use more from the grid. Without the car's capacity and a recent battery level it does the same as `cheapest` |

**Request**

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/plans/targeted/preview \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"energyWh": 22000, "departBy": "2026-06-16T07:00:00+02:00", "priority": "cheapest"}'
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "request": {
    "requiredEnergyWh": 22000,
    "departBy": "2026-06-16T07:00:00+02:00",
    "activatedAt": "2026-06-15T10:00:00+02:00",
    "targetSocPercent": null,
    "vehicleSocPercentAtRequest": null,
    "priority": "cheapest",
    "tailEnergyWh": 0,
    "restSocPercent": null
  },
  "plan": {
    "strategy": "solarPlusGrid",
    "now": "2026-06-15T10:00:00+02:00",
    "departBy": "2026-06-16T07:00:00+02:00",
    "deadline": "2026-06-16T06:45:00+02:00",
    "requiredEnergyWh": 22000,
    "deliveredEnergyWh": 0,
    "remainingEnergyWh": 22000,
    "solarEnergyWh": 15000,
    "forecastSurplusWh": 15000,
    "requiredPaceWatts": 1060,
    "gridEnergyWh": 7000,
    "ceilingEnergyWh": 228250,
    "expectedEnergyWh": 22000,
    "shortfallWh": 0,
    "gridStart": "2026-06-15T11:00:00+02:00",
    "feasibleDeparture": null,
    "socFloorPercent": 55,
    "batteryToFullWh": 2200,
    "tailEnergyWh": 0,
    "holdUntil": null,
    "forecastAsOf": "2026-06-15T09:30:00+02:00",
    "isUsable": true,
    "reason": "22.0kWh by Tue 07:00: 15.0kWh from sun, 7.0kWh from the grid starting 11:00.",
    "blocks": [
      {
        "start": "2026-06-15T10:00:00+02:00",
        "end": "2026-06-15T13:00:00+02:00",
        "source": "solar",
        "powerWatts": 5000,
        "energyWh": 15000
      },
      {
        "start": "2026-06-15T11:00:00+02:00",
        "end": "2026-06-15T13:00:00+02:00",
        "source": "grid",
        "powerWatts": 3500,
        "energyWh": 7000
      }
    ]
  },
  "cheapestPlan": null,
  "editable": {
    "planId": "Zj02MzkxNzEwNTQwMDAwMDAwMDA",
    "notBefore": null,
    "notAfter": null,
    "forbiddenWindows": null,
    "maxGridEnergyWh": null,
    "lowTariffOnly": false,
    "priceLimit": null
  }
}
```

**Response fields**

<!-- fields: TargetedPreviewResponse -->
| Field | Type | Meaning |
|---|---|---|
| `request` | [targeted request](#targeted-request) | The request as it would be recorded |
| `plan` | [targeted plan](#targeted-plan) | The plan |
| `cheapestPlan` | [targeted plan](#targeted-plan) or `null` | The same request with `cheapest`. Only when `justInTime` holds something back: the difference in `gridEnergyWh` is what waiting costs |
| `editable` | [limits](#limits) | The limits you can change and send back |

If a car can't be ready in time, the response is still a plan: `shortfallWh` says how much is missing, and
`feasibleDeparture` when it could be ready.

A request that can't be used is refused:

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/plans/targeted/preview \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"energyWh": 22000, "departBy": "2026-06-14T07:00:00+02:00"}'
```

**Response** `400`

<!-- response: 400 -->
```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Bad request",
  "status": 400,
  "detail": "The departure time is in the past."
}
```

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | The amount is missing or given both ways; the car's level is asked for but can't be used (no capacity set, no recent reading, or already reached); the departure is in the past or too far ahead, by default more than 36 hours; the price limit is out of range; or it is on with nothing to compare the price with |
| `503` | No poll has completed since the start |

### Limits you can set

These are the fields of `editable`. Leave one out, or send `null`, for no limit.

#### Limits

<!-- fields: EditablePlanBody -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `planId` | string | no | The plan you were quoted. Send it back, and the start tells you in `forecastMovedSinceQuote` whether the forecast has changed. It never stops a start |
| `notBefore` | date-time | no | The charger doesn't run before this |
| `notAfter` | date-time | no | The charger doesn't run after this |
| `forbiddenWindows` | list of [time window](#time-window) | no | Times when the charger must not run. They may overlap and be in any order |
| `maxGridEnergyWh` | number | no | The most to buy from the grid. `0` means solar only |
| `lowTariffOnly` | boolean | no (`false`) | **Deprecated**: use `priceLimit`. `true` is the same as `priceLimit` with `{"enabled": true}`. Ignored when `priceLimit` is sent. In a response it is `true` whenever a price limit is on |
| `priceLimit` | [price limit switch](#price-limit-switch) | no | Charges only while the import price is at or under the limit |

#### Time window

<!-- fields: TimeWindowBody -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `start` | date-time | yes | When it starts |
| `end` | date-time | yes | When it ends |

- **A limit can reduce what is delivered.** The missing part is in `shortfallWh`; it is not quietly bought from
  the grid.
- **Limits that leave no time to charge at all** are refused with a 400 by
  [Start a targeted charge](#start-a-targeted-charge). [Start charging](#start-charging) doesn't check them: it
  starts, and delivers nothing.
- **`priceLimit`** waits while the price is above the limit or unknown. The limit is the
  [one all modes share](#read-the-price-limit):
  - Send `{"enabled": true}` to use it as it is. If none is set, the tariff's low price is used.
  - If there is no low price either, the request is refused with a 400. That is so with `spot` import, without a
    tariff, or when the tariff doesn't have both prices. If it happens to a running charge, for example because import
    is changed to `spot`, the charge waits, with the reason `noLimit` in the status.
    **Gleanvolt 1.5 doesn't do this: there, nothing limits such a charge and it buys at any price.** With 1.5, check
    `lowTariffPricePerKwh` and `maxPricePerKwh` in [the price limit](#read-the-price-limit) first.
  - Send `maxPricePerKwh` with it, and a start sets the shared limit to that value. A preview only plans with it.
  - **To switch it off** in an `editable` you got back, send `{"enabled": false}`. `null` isn't enough, because
    `lowTariffOnly` came back as `true` and switches it on again.
  - With `maxGridEnergyWh` 0, solar only wins and `priceLimit` comes back as `null`.
- The limits stay with the request: a [stop](#stop-charging) removes them, and a restart keeps them.

### Start a targeted charge

`POST /api/v1/charging/start/targeted`

Starts a targeted charge. It takes **the same body as the preview**, so you start exactly what you previewed. It
**writes to the charger**, like [Start charging](#start-charging).

**Body:** a [targeted charge](#targeted-charge).

This one charges only after two in the morning and buys at most 8 kWh:

```bash
curl -X POST http://gleanvolt.local:8090/api/v1/charging/start/targeted \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"energyWh": 22000, "departBy": "2026-06-16T07:00:00+02:00",
       "editable": {"planId": "Zj02MzkxNzEwNTQwMDAwMDAwMDA",
                    "notBefore": "2026-06-16T02:00:00+02:00", "maxGridEnergyWh": 8000}}'
```

The response is the same object as from [Start charging](#start-charging), here with the status shortened:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "succeeded": true,
  "message": null,
  "target": {
    "requiredEnergyWh": 22000,
    "departBy": "2026-06-16T07:00:00+02:00",
    "activatedAt": "2026-06-15T10:00:00+02:00",
    "targetSocPercent": null,
    "vehicleSocPercentAtRequest": null,
    "priority": "cheapest",
    "tailEnergyWh": 0,
    "restSocPercent": null
  },
  "status": {
    "timestamp": "2026-06-15T10:00:00+02:00",
    "mode": "off",
    "state": "disabled"
  },
  "fast": null,
  "forecastMovedSinceQuote": false
}
```

[`POST /charging/start`](#start-charging) with `mode` `targeted` takes the same limits inside `target`, but
doesn't refuse limits that can't be met and never fills in `forecastMovedSinceQuote`.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | As for the preview, or the limits leave no time to charge |
| `409` | The charger is unavailable. As with any [failed start](#start-charging), an earlier Targeted request is removed |
| `503` | No poll has completed since the start |

## Battery hold

### Hold the home battery

`PUT /api/v1/battery-hold`

Stops the home battery from supplying the house, so the car charges from solar and the grid. The battery still
charges from surplus. It works with any mode and **writes to the inverter**.

**Body**

<!-- fields: BatteryHoldRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `hold` | boolean | yes | `true` to hold, `false` to release. A body without it counts as `false` |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/battery-hold \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"hold": true}'
```

The response is the same object as from [Start charging](#start-charging), here with the status shortened:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "succeeded": true,
  "message": null,
  "target": null,
  "status": {
    "timestamp": "2026-06-15T10:00:00+02:00",
    "batteryPowerWatts": -850,
    "batteryHold": {
      "enabled": true,
      "requested": false,
      "active": false,
      "targetWatts": null
    }
  },
  "fast": null,
  "forecastMovedSinceQuote": null
}
```

`target` and `fast` are always `null` here, even while such a charge is running. Read them in
[the status](#read-the-status).

`batteryHold.active` is what was last written to the inverter, not what it reports. To see whether a hold works,
look at `batteryPowerWatts` in the status after the next poll: it should not be clearly negative.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `409` | The feature is off (`BatteryHold:Enabled`) |

## Grid export

Where the inverter supports it, Gleanvolt can switch grid export by the export price. While the price is below the
minimum, or unknown, it sets the inverter's export limit to 0. Otherwise it sets it to the maximum export power.
These endpoints do what the Grid export tab does. There is no command to switch export on or off directly.

**If Gleanvolt is stopped or uninstalled while export is off, the inverter's export limit stays at 0.** Disable
export control first, and wait for the next poll.

### Read the grid export status

`GET /api/v1/grid-export`

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/grid-export
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "enabled": true,
  "supported": true,
  "dryRun": false,
  "priceFeedConfigured": true,
  "exportOn": true,
  "reason": "priceAtOrAboveMinimum",
  "pricePerKwh": 0.97,
  "minimumPricePerKwh": 0.50,
  "currency": "CZK",
  "since": "2026-06-15T08:00:00+02:00",
  "lastWriteError": null,
  "timestamp": "2026-06-15T10:00:00+02:00",
  "maximumExportPowerKw": 7.5,
  "inverterLimitKw": 7.5,
  "priceBasis": "final"
}
```

**Response fields**

<!-- fields: GridExportResponse -->
| Field | Type | Meaning |
|---|---|---|
| `enabled` | boolean | Whether export control is on |
| `supported` | boolean | Whether the inverter supports it |
| `dryRun` | boolean | `true` when it only decides, and writes nothing to the inverter |
| `priceFeedConfigured` | boolean | Whether there is an export price: a grid price plugin, or fixed export prices in the tariff |
| `exportOn` | boolean or `null` | Whether export is on; `null` when unknown or while export control is off |
| `reason` | [export reason](#export-reason) | Why |
| `pricePerKwh` | number or `null` | The export price now; `null` when there is none |
| `minimumPricePerKwh` | number | The lowest price at which export is on |
| `currency` | string | The currency of the prices |
| `since` | date-time or `null` | When `exportOn` last changed, if known |
| `lastWriteError` | string or `null` | The last failed write to the inverter; `null` without one |
| `timestamp` | date-time | When this status was made |
| `maximumExportPowerKw` | number or `null` | The maximum export power, in **kW**; `null` until it is saved or read from the inverter |
| `inverterLimitKw` | number or `null` | The inverter's real export limit at the last poll, in **kW**, also in dry run and while export control is off; `null` when it couldn't be read |
| `priceBasis` | [price basis](#price-basis) | Which export price is compared with the minimum; `final` unless it was changed |

#### Export reason

<!-- values: GridExportReason -->
| Value | Meaning |
|---|---|
| `disabled` | Export control is off |
| `priceAtOrAboveMinimum` | The price is high enough, so export is on |
| `priceBelowMinimum` | The price is too low, so export is off |
| `noPrice` | No price is known for now, so export is off |
| `inverterAtZero` | The inverter's limit is 0 and no maximum is known, so export can't be switched on. Disable export control, set `maximumExportPowerKw`, and enable it again |
| `mayStillBeOff` | Export control is off, but the 0 it set has not been replaced yet (dry run is on, or the write failed) |

#### Price basis

<!-- values: PriceBasis -->
| Value | Meaning |
|---|---|
| `final` | What a kWh sold earns |
| `spot` | The market price |

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `503` | No poll has completed since the start |

### Change the grid export settings

`PUT /api/v1/grid-export/settings`

Send at least one field. Changes apply at the next poll. It can **write to the inverter**.

**Body**

<!-- fields: GridExportSettingsRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `enabled` | boolean | no | Switches export control on or off. Switching it on needs an export price |
| `dryRun` | boolean | no | `true` to decide without writing anything to the inverter |
| `minimumPricePerKwh` | number | no | The lowest price at which export is on, from -100 to 100 |
| `priceBasis` | [price basis](#price-basis) | no | Which export price to compare. `spot` can't be used with fixed export prices, which have no spot price |
| `maximumExportPowerKw` | number | no | The inverter's export limit, in **kW**: from 0.1 to the inverter's capacity (`Pv:InverterCapacityKw`), or 655.35 when that isn't set. Only while export control is off |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/grid-export/settings \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"maximumExportPowerKw": 7.5, "minimumPricePerKwh": 0.80, "enabled": true}'
```

The response is [the grid export status](#read-the-grid-export-status) from the last poll, so the change shows
after the next one. Here it is shortened:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "enabled": false,
  "exportOn": null,
  "reason": "disabled",
  "minimumPricePerKwh": 0.50,
  "maximumExportPowerKw": 7.5
}
```

The answer is `204` without a body when no poll has completed yet.

- **Order:** the fields are applied as `enabled: false`, `dryRun`, `minimumPricePerKwh`, `priceBasis`,
  `maximumExportPowerKw`, `enabled: true`. So one request can disable export control and set the maximum, or set
  the maximum and enable it.
- **A refused field stops the request, but the fields applied before it are kept.**
- **Maximum export power** is written to the inverter at the next poll, like setting it in the SolaX app. In dry
  run it is saved, and written once dry run is off. A limit changed in the SolaX app becomes the new maximum.
- **Switching export control off** while export is off puts the maximum export power back at the next poll. In dry
  run nothing is written, and `reason` is `mayStillBeOff` until dry run is off.
- `GridExport:Enabled` and `GridExport:DryRun` in the configuration only set the starting values. Once changed
  here or in the web UI, the setting is kept.
- Prices saved by versions without spot prices have none, so with `spot` they count as unknown.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | No field is sent; a value is out of range; export control is switched on without an export price; or `spot` is used with fixed export prices |
| `409` | `maximumExportPowerKw` is sent while export control is on |

## Energy history and charging sessions

### Read the energy history

`GET /api/v1/energy/intervals`

The recorded energy, one row for each quarter of an hour, oldest first, whether a car was charging or not.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `from` | date-time | no | Start of the range. Left out, 24 hours before `to` |
| `to` | date-time | no | End of the range. Left out, now |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" \
  "http://gleanvolt.local:8090/api/v1/energy/intervals?from=2026-06-15T09:45:00%2B02:00&to=2026-06-15T10:00:00%2B02:00"
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "from": "2026-06-15T09:45:00+02:00",
  "to": "2026-06-15T10:00:00+02:00",
  "count": 1,
  "intervals": [
    {
      "periodStart": "2026-06-15T09:45:00+02:00",
      "periodEnd": "2026-06-15T10:00:00+02:00",
      "localDate": "2026-06-15",
      "timeZoneId": "Europe/Prague",
      "solarWh": 1550,
      "forecastSolarWh": 1500,
      "gridImportWh": 0,
      "gridExportWh": 90,
      "evWh": 1035,
      "batteryChargeWh": 300,
      "batteryDischargeWh": 0,
      "houseLoadWh": 1160,
      "otherLoadsWh": 125,
      "socStartPercent": 75,
      "socEndPercent": 78,
      "socMinPercent": 75,
      "socMaxPercent": 78,
      "socMeanPercent": 76.5,
      "coverage": 1,
      "sampleCount": 180,
      "exportPricePerKwh": 0.90,
      "exportEarnings": 0.081,
      "exportCurrency": "CZK"
    }
  ]
}
```

**Response fields**

<!-- fields: EnergySeriesResponse -->
| Field | Type | Meaning |
|---|---|---|
| `from` | date-time | Start of the range used |
| `to` | date-time | End of the range used |
| `count` | integer | How many rows there are |
| `intervals` | list of [energy row](#energy-row) | The rows. A row belongs to the range when it starts in it |

#### Energy row

<!-- fields: EnergyIntervalResponse -->
| Field | Type | Meaning |
|---|---|---|
| `periodStart` | date-time | Start of the row |
| `periodEnd` | date-time | End of the row |
| `localDate` | date | The day it belongs to, in the installation's time zone |
| `timeZoneId` | string | That time zone |
| `solarWh` | number | Solar production |
| `forecastSolarWh` | number or `null` | What the forecast expected; `null` without a forecast |
| `gridImportWh` | number | Bought from the grid |
| `gridExportWh` | number | Sold to the grid, a positive number |
| `evWh` | number | Delivered to the car |
| `batteryChargeWh` | number | Into the home battery |
| `batteryDischargeWh` | number | Out of the home battery, a positive number |
| `houseLoadWh` | number | Everything the house used, **with** the car |
| `otherLoadsWh` | number | What the house used without the car |
| `socStartPercent` | number | The home battery's level at the start |
| `socEndPercent` | number | Its level at the end |
| `socMinPercent` | number | Its lowest level |
| `socMaxPercent` | number | Its highest level |
| `socMeanPercent` | number | Its average level |
| `coverage` | number | How much of the time was recorded, 0 to 1. **Below 1, all the energy figures are too low**, because Gleanvolt wasn't running or couldn't read the inverter |
| `sampleCount` | integer | How many polls the row is made of |
| `exportPricePerKwh` | number or `null` | The average export price; `null` when the prices don't cover the whole row, never 0 |
| `exportEarnings` | number or `null` | What the export earned; negative when the price was |
| `exportCurrency` | string or `null` | The currency of the two |

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | `to` is not after `from`, or the range is longer than `Api:MaxQueryRange` (31 days). Ask for a longer history in several calls |
| `503` | The energy history can't be read |

### Read one day's energy

`GET /api/v1/energy/days/{date}`

One day added up, in the installation's time zone.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `date` | date | yes | The day |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/energy/days/2026-06-14
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "date": "2026-06-14",
  "timeZoneId": "Europe/Prague",
  "from": "2026-06-14T00:00:00+02:00",
  "to": "2026-06-15T00:00:00+02:00",
  "solarWh": 38000,
  "forecastSolarWh": 36500,
  "gridImportWh": 7400,
  "gridExportWh": 9200,
  "evWh": 22000,
  "batteryChargeWh": 7000,
  "batteryDischargeWh": 6300,
  "houseLoadWh": 35500,
  "otherLoadsWh": 13500,
  "socStartPercent": 45,
  "socEndPercent": 60,
  "socMinPercent": 25,
  "socMaxPercent": 100,
  "intervalCount": 96,
  "coverage": 1,
  "exportEarnings": 7.36,
  "exportCurrency": "CZK",
  "unpricedExportIntervals": 0
}
```

**Response fields**

<!-- fields: EnergyDayResponse -->
| Field | Type | Meaning |
|---|---|---|
| `date` | date | The day |
| `timeZoneId` | string | The time zone it was measured in |
| `from` | date-time | When the day started |
| `to` | date-time | When it ended. A day when the clocks change has 23 or 25 hours |
| `solarWh` | number | Solar production |
| `forecastSolarWh` | number or `null` | What the forecast expected; `null` without a forecast |
| `gridImportWh` | number | Bought from the grid |
| `gridExportWh` | number | Sold to the grid |
| `evWh` | number | Delivered to the car |
| `batteryChargeWh` | number | Into the home battery |
| `batteryDischargeWh` | number | Out of the home battery |
| `houseLoadWh` | number | Everything the house used, with the car |
| `otherLoadsWh` | number | What the house used without the car |
| `socStartPercent` | number or `null` | The home battery's level at the start; `null` when nothing was recorded, like the next three |
| `socEndPercent` | number or `null` | Its level at the end |
| `socMinPercent` | number or `null` | Its lowest level |
| `socMaxPercent` | number or `null` | Its highest level |
| `intervalCount` | integer | How many rows were recorded; a whole day has 96 |
| `coverage` | number | How much of those rows was recorded, 0 to 1. Below 1, the totals are too low |
| `exportEarnings` | number or `null` | What the export earned. `null` when no row has a price, or when they are in more than one currency |
| `exportCurrency` | string or `null` | Its currency |
| `unpricedExportIntervals` | integer | How many rows with export have no price and are missing from `exportEarnings` |

A day with nothing recorded is a `200` with zeros and `intervalCount` 0.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `503` | The energy history can't be read |

### List charging sessions

`GET /api/v1/sessions`

The charging sessions that started in a range, newest first.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `from` | date-time | no | Start of the range. Left out, 30 days before `to` |
| `to` | date-time | no | End of the range. Left out, now |
| `limit` | integer | no | The most sessions to return, up to `Api:MaxSessions` (500), which is also the default |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" "http://gleanvolt.local:8090/api/v1/sessions?limit=1"
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "from": "2026-05-16T10:00:00+02:00",
  "to": "2026-06-15T10:00:00+02:00",
  "count": 1,
  "truncated": true,
  "sessions": [
    {
      "id": "3f0c2a9e-6f0b-4c55-9d53-0c8f3a5b7e21",
      "startedAt": "2026-06-14T10:00:00+02:00",
      "endedAt": "2026-06-14T15:00:00+02:00",
      "timeZoneId": "Europe/Prague",
      "startMode": "targeted",
      "endMode": "off",
      "endReason": "targetReached",
      "controlled": true,
      "energyDeliveredWh": 22000,
      "fromSolarWh": 16500,
      "fromGridWh": 5500,
      "fromBatteryWh": 0,
      "loanedWh": 0,
      "solarFraction": 0.75,
      "peakChargingPowerWatts": 6900,
      "startBatterySocPercent": 80,
      "endBatterySocPercent": 95,
      "forecastRemainingAtStartWh": 28000,
      "sunrise": "2026-06-14T04:52:00+02:00",
      "sunset": "2026-06-14T21:13:00+02:00",
      "weatherAtStart": {
        "observedAt": "2026-06-14T09:55:00+02:00",
        "temperatureCelsius": 21.5,
        "pressurePascals": 101800,
        "humidityPercent": 48,
        "cloudsPercent": 20,
        "visibilityMetres": 10000,
        "condition": "Clouds",
        "conditionDescription": "few clouds"
      },
      "weatherAtEnd": null
    }
  ]
}
```

**Response fields**

<!-- fields: SessionListResponse -->
| Field | Type | Meaning |
|---|---|---|
| `from` | date-time | Start of the range used |
| `to` | date-time | End of the range used |
| `count` | integer | How many sessions are returned |
| `truncated` | boolean | Whether there were more than `limit` |
| `sessions` | list of [session](#session) | The sessions |

#### Session

<!-- fields: SessionResponse -->
| Field | Type | Meaning |
|---|---|---|
| `id` | UUID | Its id, for [Read one session](#read-one-session) |
| `startedAt` | date-time | When it started |
| `endedAt` | date-time or `null` | When it ended; `null` while it is running |
| `timeZoneId` | string | The installation's time zone then |
| `startMode` | [charging mode](#charging-mode) | The mode that started it |
| `endMode` | [charging mode](#charging-mode) | The mode when it ended |
| `endReason` | [end reason](#end-reason) or `null` | Why it ended; `null` while it is running |
| `controlled` | boolean | Whether Gleanvolt drove the charger, or only watched |
| `energyDeliveredWh` | number | Energy delivered to the car |
| `fromSolarWh` | number | The part from solar |
| `fromGridWh` | number | The part from the grid |
| `fromBatteryWh` | number | The part from the home battery. The three add up to `energyDeliveredWh`. They are worked out from the power flows at each poll, not metered separately |
| `loanedWh` | number | What the home battery lent |
| `solarFraction` | number or `null` | The solar share, 0 to 1; `null` when nothing was delivered |
| `peakChargingPowerWatts` | number | The highest charging power |
| `startBatterySocPercent` | number | The home battery's level at the start |
| `endBatterySocPercent` | number or `null` | Its level at the end; `null` while the session is running |
| `forecastRemainingAtStartWh` | number or `null` | Solar production the forecast still expected that day at the start |
| `sunrise` | date-time or `null` | Sunrise that day, when the weather was recorded |
| `sunset` | date-time or `null` | Sunset that day |
| `weatherAtStart` | [weather](#weather) or `null` | The weather at the start; `null` without a weather source |
| `weatherAtEnd` | [weather](#weather) or `null` | The weather at the end |

#### End reason

<!-- values: ChargingSessionEndReason -->
| Value | Meaning |
|---|---|
| `modeOff` | Somebody switched charging off |
| `sessionComplete` | The car stopped on its own limit |
| `carUnplugged` | The car was unplugged |
| `serviceStopped` | Gleanvolt was shut down |
| `interrupted` | Gleanvolt stopped without warning, such as in a power cut |
| `targetReached` | The energy asked for was delivered |
| `departurePassed` | The departure came before everything was delivered |
| `noSunLeftToday` | `solarGrid` had no strong enough sun left that day |
| `chargerTakenOver` | Somebody changed the charger's own mode |

#### Weather

<!-- fields: WeatherResponse -->
| Field | Type | Meaning |
|---|---|---|
| `observedAt` | date-time | When it was observed |
| `temperatureCelsius` | number or `null` | Temperature in °C |
| `pressurePascals` | number or `null` | Air pressure |
| `humidityPercent` | number or `null` | Relative humidity |
| `cloudsPercent` | number or `null` | Cloud cover |
| `visibilityMetres` | number or `null` | Visibility |
| `condition` | string | A short name, such as `Clouds` |
| `conditionDescription` | string | A longer description |

A weather figure the source doesn't report is `null`.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | `to` is not after `from`, or the range is longer than `Api:MaxQueryRange` (31 days) |
| `503` | The session history can't be read |

### Read one session

`GET /api/v1/sessions/{id}`

One session with its samples and events. A sample is taken every 30 seconds by default
(`SessionStore:SampleInterval`), and also when something changes. A running session can be read too; it still changes.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `id` | UUID | yes | The session's id |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" \
  http://gleanvolt.local:8090/api/v1/sessions/3f0c2a9e-6f0b-4c55-9d53-0c8f3a5b7e21
```

The response, with the session shortened and only the first sample and event:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "schemaVersion": 5,
  "session": {
    "id": "3f0c2a9e-6f0b-4c55-9d53-0c8f3a5b7e21",
    "startedAt": "2026-06-14T10:00:00+02:00",
    "energyDeliveredWh": 22000
  },
  "samples": [
    {
      "timestamp": "2026-06-14T10:00:10+02:00",
      "mode": "targeted",
      "state": "charging",
      "chargerStatus": "charging",
      "batterySocPercent": 80,
      "solarPowerWatts": 6200,
      "gridPowerWatts": -360,
      "batteryPowerWatts": 1200,
      "evChargerPowerWatts": 4140,
      "evChargingCurrentAmps": 6,
      "activeCurrentAmps": 6,
      "targetCurrentAmps": 6,
      "fromSolarWatts": 4140,
      "fromGridWatts": 0,
      "fromBatteryWatts": 0,
      "energyDeliveredWh": 12,
      "fromSolarWh": 12,
      "fromGridWh": 0,
      "fromBatteryWh": 0,
      "loanedWh": 0,
      "solarWh": 17,
      "forecastSolarWh": 17,
      "gridImportWh": 0,
      "vehicleSocPercent": 42,
      "vehicleSocCapturedAt": "2026-06-14T09:20:00+02:00",
      "surplusWatts": 5700,
      "loanPowerWatts": 0,
      "batteryHoldActive": false,
      "forecastPowerWatts": 6000
    }
  ],
  "events": [
    {
      "timestamp": "2026-06-14T10:00:00+02:00",
      "kind": "sessionStarted",
      "detail": "Targeted started."
    }
  ]
}
```

**Response fields**

<!-- fields: SessionDetailResponse -->
| Field | Type | Meaning |
|---|---|---|
| `schemaVersion` | integer | The version of the recorded format |
| `session` | [session](#session) | The session, as in [the list](#list-charging-sessions) |
| `samples` | list of [session sample](#session-sample) | The samples, oldest first |
| `events` | list of [session event](#session-event) | What happened during the session |

#### Session sample

<!-- fields: SessionSampleResponse -->
| Field | Type | Meaning |
|---|---|---|
| `timestamp` | date-time | When the poll it was taken from completed |
| `mode` | [charging mode](#charging-mode) | The charging mode |
| `state` | [control state](#control-state) | What charge control was doing |
| `chargerStatus` | [charger status](#charger-status) | The charger's own status |
| `batterySocPercent` | number | The home battery's level |
| `solarPowerWatts` | number | Solar production |
| `gridPowerWatts` | number | Grid power: positive is import |
| `batteryPowerWatts` | number | Home battery power: positive is charging |
| `evChargerPowerWatts` | number | What the charger drew |
| `evChargingCurrentAmps` | integer | The charging current, worked out from that power |
| `activeCurrentAmps` | integer or `null` | The charger's current setting, as read back |
| `targetCurrentAmps` | integer or `null` | The current Gleanvolt wanted |
| `fromSolarWatts` | number | The part of the charging power from solar |
| `fromGridWatts` | number | The part from the grid |
| `fromBatteryWatts` | number | The part from the home battery |
| `energyDeliveredWh` | number | Delivered to the car so far |
| `fromSolarWh` | number | From solar so far |
| `fromGridWh` | number | From the grid so far |
| `fromBatteryWh` | number | From the home battery so far |
| `loanedWh` | number | Lent by the home battery so far |
| `solarWh` | number | Solar production since the session started |
| `forecastSolarWh` | number or `null` | What the forecast expected for that time |
| `gridImportWh` | number | Bought from the grid since the session started, for the house and the car |
| `vehicleSocPercent` | number or `null` | The car's level, if known |
| `vehicleSocCapturedAt` | date-time or `null` | When the car reported it, often hours earlier |
| `surplusWatts` | number or `null` | The averaged surplus used for decisions |
| `loanPowerWatts` | number | What the home battery was lending |
| `batteryHoldActive` | boolean | Whether a hold was last written to the inverter |
| `forecastPowerWatts` | number or `null` | What the forecast expected for that moment |

#### Session event

<!-- fields: SessionEventResponse -->
| Field | Type | Meaning |
|---|---|---|
| `timestamp` | date-time | When it happened |
| `kind` | [event kind](#event-kind) | What happened |
| `detail` | string | A short description in English |

#### Event kind

<!-- values: ChargingSessionEventKind -->
| Value | Meaning |
|---|---|
| `sessionStarted` | The session started |
| `modeChanged` | The charging mode changed |
| `chargingStarted` | Charging started |
| `chargingPaused` | Charging paused |
| `targetCurrentChanged` | The wanted current changed |
| `batteryHoldArmed` | The battery hold was switched on |
| `batteryHoldReleased` | The battery hold was released |
| `planUnusable` | The day plan could no longer be used |
| `planUsable` | A usable day plan is back |
| `sessionEnded` | The session ended |
| `chargerStoodDown` | The charger was stopped for a wait |
| `chargerRearmed` | The charger was made ready again |

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `404` | There is no session with that id |
| `503` | The session history can't be read |

## Forecast and car

### Read the solar forecast

`GET /api/v1/forecast`

The forecast for today and tomorrow that the controller is using. It is the saved one, so this call doesn't ask
the forecast service.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `weather` | boolean | no (`false`) | `true` also fetches the current weather. That is a call to the weather service, which may count against its limit |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" "http://gleanvolt.local:8090/api/v1/forecast?weather=true"
```

The response, with two of its periods. The service was started this morning, so today isn't complete:

**Response** `200`

<!-- response: 200 -->
```json
{
  "retrievedAt": "2026-06-15T09:30:00+02:00",
  "days": [
    {
      "date": "2026-06-15",
      "expectedWh": 34200,
      "lowWh": 24100,
      "highWh": 41000,
      "peakWatts": 6200,
      "complete": false,
      "heldFrom": "2026-06-15T07:30:00+02:00"
    },
    {
      "date": "2026-06-16",
      "expectedWh": 31000,
      "lowWh": 19500,
      "highWh": 38800,
      "peakWatts": 5900,
      "complete": true,
      "heldFrom": null
    }
  ],
  "todayExpectedWh": 34200,
  "todayRemainingWh": 28000,
  "tomorrowExpectedWh": 31000,
  "peakPowerWatts": 6200,
  "periods": [
    {
      "periodStart": "2026-06-15T10:00:00+02:00",
      "periodEnd": "2026-06-15T10:30:00+02:00",
      "estimatedPowerWatts": 6000,
      "estimatedPowerWattsP10": 4200,
      "estimatedPowerWattsP90": 7100,
      "energyWh": 3000
    },
    {
      "periodStart": "2026-06-15T10:30:00+02:00",
      "periodEnd": "2026-06-15T11:00:00+02:00",
      "estimatedPowerWatts": 6100,
      "estimatedPowerWattsP10": 4300,
      "estimatedPowerWattsP90": 7200,
      "energyWh": 3050
    }
  ],
  "weather": {
    "observedAt": "2026-06-15T09:55:00+02:00",
    "temperatureCelsius": 21.5,
    "pressurePascals": 101800,
    "humidityPercent": 48,
    "cloudsPercent": 20,
    "visibilityMetres": 10000,
    "condition": "Clouds",
    "conditionDescription": "few clouds"
  }
}
```

**Response fields**

<!-- fields: ForecastResponse -->
| Field | Type | Meaning |
|---|---|---|
| `retrievedAt` | date-time or `null` | When the forecast was fetched; `null` without one |
| `days` | list of [forecast day](#forecast-day) | Today and tomorrow. A day without a forecast is left out, not zero |
| `todayExpectedWh` | number or `null` | Production expected for the whole of today |
| `todayRemainingWh` | number or `null` | Production expected from now to the end of today |
| `tomorrowExpectedWh` | number or `null` | Production expected for tomorrow |
| `peakPowerWatts` | number | The strongest period of the two days |
| `periods` | list of [forecast period](#forecast-period) | The periods of both days, oldest first, including those already over. A day's periods add up to its `expectedWh` |
| `weather` | [weather](#weather) or `null` | The current weather; `null` when not asked for, not set up, or not available |

#### Forecast day

<!-- fields: ForecastDayResponse -->
| Field | Type | Meaning |
|---|---|---|
| `date` | date | The day |
| `expectedWh` | number | Expected production |
| `lowWh` | number | The cautious estimate: 9 days in 10 make more |
| `highWh` | number | The optimistic estimate: 1 day in 10 makes more |
| `peakWatts` | number | The strongest period |
| `complete` | boolean | Whether the forecast covers the whole day. **If `false`, the figures cover only the part from `heldFrom`.** This is normal on the day Gleanvolt is started |
| `heldFrom` | date-time or `null` | Where the day's periods start, when it isn't complete |

#### Forecast period

<!-- fields: ForecastPeriodResponse -->
| Field | Type | Meaning |
|---|---|---|
| `periodStart` | date-time | Start of the period |
| `periodEnd` | date-time | End of the period |
| `estimatedPowerWatts` | number | The expected average power |
| `estimatedPowerWattsP10` | number or `null` | The cautious estimate, if the source gives one |
| `estimatedPowerWattsP90` | number or `null` | The optimistic estimate, if the source gives one |
| `energyWh` | number | The expected energy |

### Read the car

`GET /api/v1/vehicle`

What the car last reported. **Check its age:** a car often reports hours late.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/vehicle
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "available": true,
  "capturedAt": "2026-06-15T09:20:00+02:00",
  "ageSeconds": 2400,
  "stale": false,
  "socPercent": 42,
  "rangeMetres": 168000,
  "chargeTimeRemainingSeconds": 21600,
  "chargeState": "charging",
  "plugState": "connected",
  "sourceId": "volkswagen",
  "canTargetSoc": true,
  "vehicle": {
    "id": "family-car",
    "name": "Family car",
    "make": "Volkswagen",
    "model": "ID.4",
    "batteryCapacityWh": 77000,
    "chargeEfficiency": 0.9,
    "phases": 3,
    "minChargingCurrentAmps": 6,
    "maxChargingCurrentAmps": 16
  }
}
```

**Response fields**

<!-- fields: VehicleResponse -->
| Field | Type | Meaning |
|---|---|---|
| `available` | boolean | Whether the car has reported anything. `false` is normal when nothing reads the car |
| `capturedAt` | date-time or `null` | When the car reported it |
| `ageSeconds` | number or `null` | How old the reading is |
| `stale` | boolean | Whether it is too old to use: by default more than 12 hours (`Vehicle:MaxAge`) |
| `socPercent` | number or `null` | The car's battery level |
| `rangeMetres` | number or `null` | Its range |
| `chargeTimeRemainingSeconds` | number or `null` | How long the car expects to charge |
| `chargeState` | [car charge state](#car-charge-state) | What the car says it is doing |
| `plugState` | [car plug state](#car-plug-state) | Whether the car says it is plugged in. The charger's view is `carConnected` in [the status](#read-the-status) |
| `sourceId` | string or `null` | Where the reading came from |
| `canTargetSoc` | boolean | Whether the car's level and its capacity are known, so a charge can be asked for by level. It doesn't look at the age: if `stale` is `true`, such a request is refused. Then ask in `energyWh` |
| `vehicle` | [car](#car) or `null` | The car as set up in Gleanvolt; `null` when none is |

#### Car charge state

<!-- values: VehicleChargeState -->
| Value | Meaning |
|---|---|
| `unknown` | Not reported |
| `idle` | Not charging |
| `charging` | Charging |
| `complete` | Finished on its own limit |

#### Car plug state

<!-- values: VehiclePlugState -->
| Value | Meaning |
|---|---|
| `unknown` | Not reported |
| `disconnected` | Not plugged in |
| `connected` | Plugged in, charging or not |

#### Car

<!-- fields: EvResponse -->
| Field | Type | Meaning |
|---|---|---|
| `id` | string | Its id |
| `name` | string | Its name |
| `make` | string | The manufacturer |
| `model` | string | The model |
| `batteryCapacityWh` | number | Usable battery capacity; 0 when not entered |
| `chargeEfficiency` | number | The share of the charger's energy that reaches the battery |
| `phases` | integer or `null` | How many phases it charges on, if entered |
| `minChargingCurrentAmps` | integer or `null` | The lowest current it charges at, if entered |
| `maxChargingCurrentAmps` | integer or `null` | The highest current it charges at, if entered |

## Prices and tariff

There are three views of prices:

- [Grid prices](#read-the-grid-prices): what the grid price plugin published.
- [The price timeline](#read-the-price-timeline): **what a kWh really costs and earns**, after your tariff
  settings. Use this one for decisions.
- [The tariff](#read-the-tariff): when low and high tariff apply.

### Read the grid prices

`GET /api/v1/grid-prices`

The prices as the [grid price plugin](WRITING_A_PLUGIN.md#the-grid-price-kind) published them, oldest first.
Tomorrow's are there as soon as they are published.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `from` | date-time | no | Start of the range. Left out, two days before `to` |
| `to` | date-time | no | End of the range. Left out, two days after `from`. With both left out, the range is today and tomorrow |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" \
  "http://gleanvolt.local:8090/api/v1/grid-prices?from=2026-06-15T10:00:00%2B02:00&to=2026-06-15T12:00:00%2B02:00"
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "from": "2026-06-15T10:00:00+02:00",
  "to": "2026-06-15T12:00:00+02:00",
  "count": 2,
  "slots": [
    {
      "start": "2026-06-15T10:00:00+02:00",
      "end": "2026-06-15T11:00:00+02:00",
      "currency": "CZK",
      "import": {
        "spotPerKwh": 1.42,
        "finalPerKwh": 1.72
      },
      "export": {
        "spotPerKwh": 1.42,
        "finalPerKwh": 0.97
      }
    },
    {
      "start": "2026-06-15T11:00:00+02:00",
      "end": "2026-06-15T12:00:00+02:00",
      "currency": "CZK",
      "import": {
        "spotPerKwh": 0.85,
        "finalPerKwh": 1.15
      },
      "export": {
        "spotPerKwh": 0.85,
        "finalPerKwh": 0.40
      }
    }
  ]
}
```

**Response fields**

<!-- fields: GridPriceSeriesResponse -->
| Field | Type | Meaning |
|---|---|---|
| `from` | date-time | Start of the range used |
| `to` | date-time | End of the range used |
| `count` | integer | How many slots there are |
| `slots` | list of [price slot](#price-slot) | The slots that overlap the range; empty when there is no plugin or nothing is published yet |

#### Price slot

<!-- fields: GridPriceSlotResponse -->
| Field | Type | Meaning |
|---|---|---|
| `start` | date-time | Start of the slot |
| `end` | date-time | End of the slot; a slot is 5 to 60 minutes long |
| `currency` | string | The currency of the prices |
| `import` | [slot price](#slot-price) or `null` | The price of a kWh you buy; `null` when the plugin doesn't give one |
| `export` | [slot price](#slot-price) or `null` | The price of a kWh you sell; `null` when the plugin doesn't give one |

#### Slot price

<!-- fields: GridSlotPriceResponse -->
| Field | Type | Meaning |
|---|---|---|
| `spotPerKwh` | number or `null` | The market price; `null` for slots saved before Gleanvolt kept it |
| `finalPerKwh` | number | What you pay or are paid. For import, distribution is **not** included |

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | `to` is not after `from`, or the range is longer than `Api:MaxQueryRange` (31 days) |
| `503` | The prices can't be read |

### Read the price timeline

`GET /api/v1/grid-prices/timeline`

What a kWh costs and earns, worked out from the tariff settings:

- **Import**, `fixed`: the tariff's price. `spot`: the plugin's price plus the tariff's distribution.
- **Export**, `fixed`: the tariff's export price. `spot`: the plugin's price.

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `from` | date-time | no | Start of the range. Left out, two days before `to` |
| `to` | date-time | no | End of the range. Left out, two days after `from`. With both left out, the range is today and tomorrow |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" \
  "http://gleanvolt.local:8090/api/v1/grid-prices/timeline?from=2026-06-15T10:00:00%2B02:00&to=2026-06-15T12:00:00%2B02:00"
```

Import is fixed and export is spot here:

**Response** `200`

<!-- response: 200 -->
```json
{
  "from": "2026-06-15T10:00:00+02:00",
  "to": "2026-06-15T12:00:00+02:00",
  "currency": "CZK",
  "slots": [
    {
      "start": "2026-06-15T10:00:00+02:00",
      "end": "2026-06-15T11:00:00+02:00",
      "importFinalPerKwh": 4.80,
      "importSpotPerKwh": null,
      "exportFinalPerKwh": 0.97,
      "exportSpotPerKwh": 1.42
    },
    {
      "start": "2026-06-15T11:00:00+02:00",
      "end": "2026-06-15T12:00:00+02:00",
      "importFinalPerKwh": 4.80,
      "importSpotPerKwh": null,
      "exportFinalPerKwh": 0.40,
      "exportSpotPerKwh": 0.85
    }
  ]
}
```

**Response fields**

<!-- fields: GridPriceTimelineResponse -->
| Field | Type | Meaning |
|---|---|---|
| `from` | date-time | Start of the range used |
| `to` | date-time | End of the range used |
| `currency` | string | The currency of all the prices |
| `slots` | list of [price stretch](#price-stretch) | The stretches, in order. A stretch with no known price is left out |

#### Price stretch

<!-- fields: ResolvedGridPriceResponse -->
| Field | Type | Meaning |
|---|---|---|
| `start` | date-time | Start of the stretch |
| `end` | date-time | End of the stretch. A new one starts wherever a price or a tariff changes |
| `importFinalPerKwh` | number or `null` | What a kWh you buy costs, with distribution |
| `importSpotPerKwh` | number or `null` | The market price, when import is `spot` |
| `exportFinalPerKwh` | number or `null` | What a kWh you sell earns |
| `exportSpotPerKwh` | number or `null` | The market price, when export is `spot` |

A price that isn't known is `null`. Fixed prices for a day other than today and tomorrow are today's.

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | `to` is not after `from`, or the range is longer than `Api:MaxQueryRange` (31 days) |

### Read the tariff

`GET /api/v1/tariff`

When [low and high tariff](CONFIGURATION.md#grid-tariff-the-tariff-section) apply, and which applies now.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/tariff
```

The response, with two of its windows:

**Response** `200`

<!-- response: 200 -->
```json
{
  "provider": "Table",
  "providerName": "Table",
  "currency": "CZK",
  "unavailable": null,
  "now": {
    "rate": "high",
    "pricePerKwh": 4.80,
    "until": "2026-06-15T22:00:00+02:00",
    "exportPricePerKwh": null
  },
  "windows": [
    {
      "start": "2026-06-15T06:00:00+02:00",
      "end": "2026-06-15T22:00:00+02:00",
      "rate": "high",
      "pricePerKwh": 4.80,
      "exportPricePerKwh": null
    },
    {
      "start": "2026-06-15T22:00:00+02:00",
      "end": "2026-06-16T06:00:00+02:00",
      "rate": "low",
      "pricePerKwh": 2.10,
      "exportPricePerKwh": null
    }
  ],
  "lowPricePerKwh": 2.10,
  "highPricePerKwh": 4.80,
  "origin": null,
  "receivedAt": null,
  "importPricing": "fixed"
}
```

**Response fields**

<!-- fields: TariffResponse -->
| Field | Type | Meaning |
|---|---|---|
| `provider` | string | The selected tariff provider's id |
| `providerName` | string or `null` | Its name; `null` when this build doesn't have it |
| `currency` | string | The currency of all the prices |
| `unavailable` | string or `null` | Why the selected provider gives no tariff; `null` when it does |
| `now` | [tariff now](#tariff-now) or `null` | The tariff now; `null` without one |
| `windows` | list of [tariff window](#tariff-window) | The low and high windows, as far ahead as they are known. Empty without a tariff, which means **no restriction**, not low tariff all the time |
| `lowPricePerKwh` | number or `null` | The low price; `null` when not entered |
| `highPricePerKwh` | number or `null` | The high price; `null` when not entered |
| `origin` | string or `null` | The program the windows came from, with the `External` provider |
| `receivedAt` | date-time or `null` | When it sent them |
| `importPricing` | [pricing](#pricing) | How import is priced. With `spot`, the prices here except `now.pricePerKwh` are **only the distribution**; the [price timeline](#read-the-price-timeline) has the whole price |

#### Tariff now

<!-- fields: TariffNowResponse -->
| Field | Type | Meaning |
|---|---|---|
| `rate` | [rate](#rate) | The rate |
| `pricePerKwh` | number or `null` | The whole price of a kWh now; `null` when not known |
| `until` | date-time or `null` | When the rate changes, if known |
| `exportPricePerKwh` | number or `null` | The fixed export price now; `null` without one |

#### Tariff window

<!-- fields: TariffWindowResponse -->
| Field | Type | Meaning |
|---|---|---|
| `start` | date-time | Start of the window |
| `end` | date-time | End of the window |
| `rate` | [rate](#rate) | The rate |
| `pricePerKwh` | number or `null` | The tariff's price in it; `null` when not entered |
| `exportPricePerKwh` | number or `null` | The fixed export price in it; `null` without one |

#### Rate

<!-- values: TariffRate -->
| Value | Meaning |
|---|---|
| `low` | Low tariff |
| `high` | High tariff |

#### Pricing

<!-- values: GridPricing -->
| Value | Meaning |
|---|---|
| `fixed` | The tariff's own prices are the whole price |
| `spot` | The grid price plugin's price. For import, the tariff's distribution is added |

### List the tariff providers

`GET /api/v1/tariff/providers`

The tariff providers this build has. The response is a list.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/tariff/providers
```

**Response** `200`

<!-- response: 200 -->
```json
[
  {
    "id": "None",
    "name": "None",
    "selected": false
  },
  {
    "id": "Table",
    "name": "Table",
    "selected": true
  }
]
```

**Response fields**

<!-- fields: TariffProviderResponse -->
| Field | Type | Meaning |
|---|---|---|
| `id` | string | Its id, for `provider` in the settings |
| `name` | string | Its name |
| `selected` | boolean | Whether it is the one in use |

### Read the tariff settings

`GET /api/v1/tariff/settings`

The tariff settings as they are saved.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/tariff/settings
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "provider": "Table",
  "lowPricePerKwh": 2.10,
  "highPricePerKwh": 4.80,
  "settings": {
    "table": {
      "weekday": [
        { "start": "22:00", "end": "24:00" },
        { "start": "00:00", "end": "06:00" }
      ],
      "weekend": [
        { "start": "00:00", "end": "24:00" }
      ]
    }
  },
  "warnings": [],
  "importPricing": "fixed",
  "exportPricing": "spot",
  "exportLowPricePerKwh": null,
  "exportHighPricePerKwh": null,
  "distributionLowPerKwh": null,
  "distributionHighPerKwh": null
}
```

**Response fields**

<!-- fields: TariffSettingsResponse -->
| Field | Type | Meaning |
|---|---|---|
| `provider` | string | The selected provider's id |
| `lowPricePerKwh` | number or `null` | The low price, for `fixed` import |
| `highPricePerKwh` | number or `null` | The high price, for `fixed` import |
| `settings` | object | Each provider's own settings, also of those not selected |
| `warnings` | list of [tariff problem](#tariff-problem) | After a save, what looks odd but was saved; empty when reading |
| `importPricing` | [pricing](#pricing) | How import is priced |
| `exportPricing` | [pricing](#pricing) | How export is priced |
| `exportLowPricePerKwh` | number or `null` | The export price in low tariff, for `fixed` export |
| `exportHighPricePerKwh` | number or `null` | The export price in high tariff, for `fixed` export |
| `distributionLowPerKwh` | number or `null` | Distribution in low tariff, for `spot` import |
| `distributionHighPerKwh` | number or `null` | Distribution in high tariff, for `spot` import |

#### Tariff problem

<!-- fields: TariffProblemResponse -->
| Field | Type | Meaning |
|---|---|---|
| `field` | string | The field it is about, such as `lowPricePerKwh` or `table.weekday` |
| `row` | integer or `null` | The row in a list, counted from 0; `null` otherwise |
| `message` | string | What is wrong |
| `isWarning` | boolean | `true` when the settings were saved anyway |

### Change the tariff settings

`PUT /api/v1/tariff/settings`

Saves the tariff settings. They apply at once, without a restart.

**Body**

<!-- fields: TariffSettingsRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `provider` | string | yes | The provider to select, from [the list](#list-the-tariff-providers); `None` for no tariff |
| `lowPricePerKwh` | number | no | The low price, for `fixed` import. **Left out, it is removed** |
| `highPricePerKwh` | number | no | The high price, for `fixed` import. **Left out, it is removed** |
| `settings` | object | no | Providers' own settings by key. A key you send replaces that provider's settings; the others are kept. For `Table` the key is `table`, with the low tariff periods in `weekday` and `weekend` |
| `importPricing` | [pricing](#pricing) | no | How import is priced. Left out, it is kept together with the distribution. Sent, the distribution is taken from this request, and left out it is removed |
| `exportPricing` | [pricing](#pricing) | no | How export is priced. Left out, it is kept together with the export prices. Sent, the export prices are taken from this request, and left out they are removed |
| `exportLowPricePerKwh` | number | no | The export price in low tariff, for `fixed` export |
| `exportHighPricePerKwh` | number | no | The export price in high tariff, for `fixed` export |
| `distributionLowPerKwh` | number | no | Distribution in low tariff, for `spot` import |
| `distributionHighPerKwh` | number | no | Distribution in high tariff, for `spot` import |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/tariff/settings \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"provider": "Table", "lowPricePerKwh": 2.10, "highPricePerKwh": 4.80,
       "settings": {"table": {"weekday": [{"start": "22:00", "end": "24:00"}, {"start": "00:00", "end": "06:00"}],
                              "weekend": [{"start": "00:00", "end": "24:00"}]}}}'
```

The response has [the settings as they are now saved](#read-the-tariff-settings), here shortened:

**Response** `200`

<!-- response: 200 shortened -->
```json
{
  "provider": "Table",
  "lowPricePerKwh": 2.10,
  "highPricePerKwh": 4.80,
  "warnings": []
}
```

If something is wrong, nothing is saved and `problems` lists everything, each entry a
[tariff problem](#tariff-problem):

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/tariff/settings \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"provider": "Hourly"}'
```

**Response** `400`

<!-- response: 400 -->
```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Tariff not saved",
  "status": 400,
  "detail": "provider: There is no tariff provider called Hourly in this build.",
  "problems": [
    {
      "field": "provider",
      "row": null,
      "message": "There is no tariff provider called Hourly in this build.",
      "isWarning": false
    }
  ]
}
```

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | A setting is wrong, or `provider` is missing |

## Plugins

### List the external providers

`GET /api/v1/providers`

The kinds of [plugin](WRITING_A_PLUGIN.md) Gleanvolt can take data from, and whether one is connected. The response
is a list with one entry for each kind. Tokens are made in the web UI, not here.

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/providers
```

The response, with one of its kinds:

**Response** `200`

<!-- response: 200 -->
```json
[
  {
    "kind": "grid-price",
    "name": "Grid price",
    "hubPath": "/providers/grid-price",
    "hasToken": true,
    "state": "connected",
    "providerId": "spotovky",
    "providerName": "Spotovky",
    "providerVersion": "1.0.2",
    "since": "2026-06-12T10:00:00+02:00",
    "lastDataAt": "2026-06-15T09:00:00+02:00",
    "lastProblems": [],
    "healthy": true,
    "statusMessage": null,
    "unanswered": false,
    "needsOwner": false,
    "statusCode": null,
    "statusText": null,
    "rememberedProviderId": "spotovky",
    "lastRefusal": null
  }
]
```

**Response fields**

<!-- fields: ExternalProviderResponse -->
| Field | Type | Meaning |
|---|---|---|
| `kind` | string | The kind's id: `tariff`, `solar-forecast`, `vehicle`, `charger`, `inverter`, `grid-price` or `weather` |
| `name` | string | Its name |
| `hubPath` | string | Where a plugin of this kind connects |
| `hasToken` | boolean | Whether the plugin token exists. There is one for all kinds, and without it nothing can connect |
| `state` | [provider state](#provider-state) | Whether a plugin is connected |
| `providerId` | string or `null` | The id of the plugin that is or was connected |
| `providerName` | string or `null` | Its name |
| `providerVersion` | string or `null` | Its version |
| `since` | date-time or `null` | When the current state started |
| `lastDataAt` | date-time or `null` | When its data was last accepted |
| `lastProblems` | list of strings | Why its last data was refused; empty when it wasn't |
| `healthy` | boolean or `null` | What the plugin last said about itself; `null` when it said nothing |
| `statusMessage` | string or `null` | Its message with that |
| `unanswered` | boolean | `true` when it didn't answer Gleanvolt's last request in time |
| `needsOwner` | boolean | `true` when only the owner can fix it, for example by signing in again |
| `statusCode` | string or `null` | The code of its report, such as `needs-sign-in` or `unreachable` |
| `statusText` | string or `null` | The report in English |
| `rememberedProviderId` | string or `null` | For a charger, inverter, car or grid price: the plugin Gleanvolt remembers, the only one it lets in until the owner presses **Forget**. `null` when it remembers none, and for other kinds |
| `lastRefusal` | [refused connection](#refused-connection) or `null` | The last connection that was refused; `null` when there was none, or one has been accepted since |

#### Provider state

<!-- values: ExternalProviderState -->
| Value | Meaning |
|---|---|
| `off` | The kind is switched off |
| `waiting` | On, but nothing has connected since the start |
| `connected` | A plugin is connected |
| `disconnected` | A plugin was connected and is gone. Its last data is kept |

#### Refused connection

<!-- fields: ExternalProviderRefusalResponse -->
| Field | Type | Meaning |
|---|---|---|
| `providerId` | string | The refused plugin's id |
| `providerName` | string | Its name |
| `code` | string | Why, as a code: such as `limits` (the charger can't do what the settings ask) or `another-provider` |
| `reason` | string | Why, in English |
| `at` | date-time | When |

## Deprecated endpoints

These still work and will be **removed in the release after 1.5**.

### Read the export prices

`GET /api/v1/export-prices`

**Deprecated.** Use [the price timeline](#read-the-price-timeline).

**Parameters**

<!-- parameters -->
| Parameter | Type | Required | Meaning |
|---|---|---|---|
| `from` | date-time | no | Start of the range. Left out, two days before `to` |
| `to` | date-time | no | End of the range. Left out, two days after `from`. With both left out, the range is today and tomorrow |

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" \
  "http://gleanvolt.local:8090/api/v1/export-prices?from=2026-06-15T10:00:00%2B02:00&to=2026-06-15T11:00:00%2B02:00"
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "from": "2026-06-15T10:00:00+02:00",
  "to": "2026-06-15T11:00:00+02:00",
  "count": 1,
  "slots": [
    {
      "start": "2026-06-15T10:00:00+02:00",
      "end": "2026-06-15T11:00:00+02:00",
      "pricePerKwh": 0.97,
      "currency": "CZK"
    }
  ]
}
```

**Response fields**

<!-- fields: ExportPriceSeriesResponse -->
| Field | Type | Meaning |
|---|---|---|
| `from` | date-time | Start of the range used |
| `to` | date-time | End of the range used |
| `count` | integer | How many slots there are |
| `slots` | list of [export price slot](#export-price-slot) | The stretches with a known export price |

#### Export price slot

<!-- fields: ExportPriceSlotResponse -->
| Field | Type | Meaning |
|---|---|---|
| `start` | date-time | Start of the slot |
| `end` | date-time | End of the slot |
| `pricePerKwh` | number | What a kWh you sell earns |
| `currency` | string | Its currency |

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | `to` is not after `from`, or the range is longer than `Api:MaxQueryRange` (31 days) |

### Read low tariff only

`GET /api/v1/charging/low-tariff-only`

**Deprecated.** Use [the price limit](#read-the-price-limit).

**Request**

```bash
curl -H "Authorization: Bearer $API_KEY" http://gleanvolt.local:8090/api/v1/charging/low-tariff-only
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "fastNoBattery": false,
  "solarGrid": true,
  "tariffKnown": true
}
```

**Response fields**

<!-- fields: LowTariffOnlyResponse -->
| Field | Type | Meaning |
|---|---|---|
| `fastNoBattery` | boolean | Whether the price limit is on for `fastNoBattery` |
| `solarGrid` | boolean | Whether the price limit is on for `solarGrid` |
| `tariffKnown` | boolean | Whether a tariff is selected |

### Change low tariff only

`PUT /api/v1/charging/low-tariff-only`

**Deprecated.** Use [the price limit](#change-the-price-limit). `true` switches the mode's price limit on, at the
limit already set or, without one, at the tariff's low price. `false` switches it off.

**Body**

<!-- fields: LowTariffOnlyRequest -->
| Field | Type | Required | Meaning |
|---|---|---|---|
| `fastNoBattery` | boolean | no | For `fastNoBattery` |
| `solarGrid` | boolean | no | For `solarGrid` |

**Request**

```bash
curl -X PUT http://gleanvolt.local:8090/api/v1/charging/low-tariff-only \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"fastNoBattery": true}'
```

**Response** `200`

<!-- response: 200 -->
```json
{
  "fastNoBattery": true,
  "solarGrid": true,
  "tariffKnown": true
}
```

**Errors**

<!-- errors -->
| Status | When |
|---|---|
| `400` | No limit is set and there is no low price to use (`spot` import, or the tariff doesn't have both prices), or there is no tariff. `fastNoBattery` is handled first, so when `solarGrid` is refused, the change to `fastNoBattery` is kept |

## What the API does not do

- **Stop the service.** That is done from the web UI, or from Home Assistant over MQTT.
- **Write raw Modbus registers.**
- **TLS, users, per-key scopes or rate limiting.** It is a LAN appliance with shared keys, like the web
  UI.
- **Serve a Swagger or Scalar viewer.** Use the document with a tool of your choice, or `curl`.

## Changes that can break a client

Most changes only add: a new field, a new endpoint. These changed or removed something a client may
read, newest first.

- **#583, after 1.5:** a Targeted request with its price limit on, and neither a limit set nor a low price in the
  tariff, is a 400. It was accepted and charged at any price. In the status, `priceLimit.limitPerKwh` can be `null` and
  `priceLimit.reason` can be `noLimit`, when a running charge gets into that state.

- **Grid prices, step 4:** low tariff only became a **price limit**. `/charging/low-tariff-only`, the
  Targeted `editable.lowTariffOnly` and the status's `lowTariff` still work and are deprecated, to be removed
  in the release after 1.5. Two things behave differently: `PUT /charging/low-tariff-only` with `true` is a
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
