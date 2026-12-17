# Writing a plugin

A **plugin** is a small program that gives Gleanvolt data or drives a device for it. Gleanvolt decides how the car
charges. A plugin does the talking: it reads an inverter, sets a charger's current, reads a car's battery level, or
brings in prices or the weather.

A plugin runs as its own program. It can run on the same computer as Gleanvolt or on another one in the network. It
connects to Gleanvolt's web port and sends its data in a public, versioned format. If a plugin crashes or hangs, only
its own data gets old. It cannot slow Gleanvolt down.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/how-a-plugin-works-dark.svg">
  <img src="images/how-a-plugin-works.svg" width="100%"
       alt="How a plugin works. The plugin is its own program: your code reads the device and carries out commands, and the SDK handles the connection, pairing and the plugin's own page. 1: the plugin sends a pairing request to Gleanvolt. 2: the owner presses Accept, and the plugin gets the token. 3: the plugin connects to its kind's hub with the token: hello, publish, requests and commands. Gleanvolt shows the plugin's own page on Settings. Below the plugin is the device or data source, reached over Modbus, HTTP or a cloud API.">
</picture>

Each plugin is of one **kind**. The kind says what it does:

| Kind | What it does | Hub | Turned on by |
| --- | --- | --- | --- |
| `inverter` | Reads the inverter. Holds the home battery and limits export when asked. | `/providers/inverter` | Always on |
| `charger` | Reads the EV charger. Starts, stops and sets the current when asked. | `/providers/charger` | Always on |
| `vehicle` | Reads the car's battery level and charging state. | `/providers/vehicle` | Accepting it under **Settings → Plugins** |
| `grid-price` | Sends what grid electricity costs and earns, slot by slot. | `/providers/grid-price` | Accepting it under **Settings → Plugins** |
| `tariff` | Sends the low and high tariff times, in place of the tariff table. | `/providers/tariff` | Choosing **External** under **Settings → Tariff** and saving |
| `solar-forecast` | Sends the solar forecast, in place of Solcast. | `/providers/solar-forecast` | Choosing **External** under **Settings → Solar forecast** and saving |
| `weather` | Sends the current weather at the site. | `/providers/weather` | Choosing **External** under **Settings → Weather** and saving |

A **hub** is the address on Gleanvolt's web port that a plugin of one kind connects to. Gleanvolt has one active
plugin per kind. The owner sees each kind's connection on **Settings → Plugins**. A program can read the same at
[`GET /api/v1/providers`](HTTP_API.md).

## Start here

1. **Copy the nearest plugin.** Pick your kind in the table below and copy the plugin or sample it names. Each one is
   a complete program with its own solution and tests.
2. **Build on the SDK.** Reference the package in the table. It is on nuget.org under the MIT licence, so your plugin
   can use any licence. Change the id and the name, then write the part that talks to your device or service.
3. **Test it without Gleanvolt.** `Gleanvolt.Providers.Testing` plays Gleanvolt's side in a unit test (see
   [Testing without Gleanvolt](#testing-without-gleanvolt)).
4. **Run it with a real Gleanvolt.** Start the plugin. It finds Gleanvolt and asks to be paired. Press **Accept** under
   **Settings → Plugins**, after checking the code (see [Pairing](#pairing)). For a plugin that writes to a device,
   start in dry run:
   - **A charger:** turn on `ChargeControl:DryRun`. Gleanvolt then sends no commands.
   - **An inverter:** `BatteryHold:DryRun` and `GridExport:DryRun` are on by default. Gleanvolt still sends
     `SetBatteryHold` and `SetExport`, with `dryRun: true`, and the plugin must write nothing.
5. **Share it.** Open a pull request to the plugin repository for its kind, or keep it in a repository of your own
   and ask to have it listed.

| Kind | Package | Copy | Skill for an AI agent |
| --- | --- | --- | --- |
| `inverter` | `Gleanvolt.Inverters.Hosting` | [solax-inverter or huawei-inverter](https://github.com/mpospisil/gleanvolt-inverters) | [gleanvolt-inverter-plugin](../skills/gleanvolt-inverter-plugin/SKILL.md) |
| `charger` | `Gleanvolt.Chargers.Hosting` | [solax, huawei, goe, shelly or alfen](https://github.com/mpospisil/gleanvolt-chargers) | [gleanvolt-charger-plugin](../skills/gleanvolt-charger-plugin/SKILL.md) |
| `vehicle` | `Gleanvolt.Cars.Hosting` | [the car sample](https://github.com/mpospisil/gleanvolt-cars/tree/main/sample) | none yet |
| `grid-price` | `Gleanvolt.Feeds.Hosting` | [spotovky or pvpc](https://github.com/mpospisil/gleanvolt-feeds) | [gleanvolt-grid-price-plugin](../skills/gleanvolt-grid-price-plugin/SKILL.md) |
| `weather` | `Gleanvolt.Feeds.Hosting` | [openweather](https://github.com/mpospisil/gleanvolt-feeds/tree/main/openweather) | none yet |
| `solar-forecast` | `Gleanvolt.Feeds.Hosting` | [the solar sample](https://github.com/mpospisil/gleanvolt-feeds/tree/main/solar-sample) | none yet |
| `tariff` | `Gleanvolt.Feeds.Hosting` | [the tariff sample](https://github.com/mpospisil/gleanvolt-feeds/tree/main/tariff-sample) | none yet |

A skill teaches an AI agent, such as Claude Code, to write and test a plugin with you. The
[skills README](../skills/README.md) shows how to install one.

The plugins that exist today are listed under [Shipped plugins](#shipped-plugins).

## Writing one in .NET

Reference `Gleanvolt.Providers.Client` from nuget.org. It brings `Gleanvolt.Providers.Contracts` with it. Both are
MIT. A plugin is an ordinary .NET worker service:

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddGleanvoltTariffProvider<MyTariff>(options =>
{
    options.Endpoint = new Uri("http://gleanvolt.local:8090");
    options.Token = builder.Configuration["Gleanvolt:Token"] ?? string.Empty;   // optional: empty, the provider pairs (below)
    options.ProviderId = "my-tariff";
    options.Name = "My tariff";
});
builder.Build().Run();

sealed class MyTariff : ITariffSource
{
    public Task<TariffData> GetTariffAsync(TariffWelcome site, CancellationToken cancellationToken) => ...;
}
```

**What the SDK does for you.**

- It connects to Gleanvolt and tries again until Gleanvolt answers. It waits 2 seconds at first and doubles the wait
  up to 1 minute.
- It does the same whenever the connection is lost, for as long as the plugin runs. So the plugin can start before
  Gleanvolt, and Gleanvolt can restart or be updated while the plugin runs.
- It says hello on every new connection.
- It publishes once after every accepted hello, and it answers every refresh request.
- After a refusal it waits longer before it tries again.

To publish at other times, for example when day-ahead prices come out, resolve `TariffProviderConnection` and call
`PublishNowAsync`.

**The other kinds** work the same way, with their own names:

- **Solar forecast:** `AddGleanvoltSolarForecastProvider<T>` and an `ISolarForecastSource`. Its
  `GetForecastAsync(PvSite site, …)` returns a `SolarForecastData`. The connection is `SolarForecastProviderConnection`.
- **Car:** `AddGleanvoltVehicleProvider<T>` and an `IVehicleSource`. Its `GetReadingAsync(VehicleInfo car, …)` returns
  a `VehicleReading`, or null when it has nothing yet. The connection is `VehicleProviderConnection`. Gleanvolt does
  not poll a car plugin, so call `PublishNowAsync` whenever the car reports something new.
- **Weather:** `AddGleanvoltWeatherProvider<T>` and an `IWeatherSource`. Its `GetReadingAsync(WeatherSite site, …)`
  returns a `WeatherData`, or null when it has nothing, for example when there is no key yet or the service is down.
  Say why with `ReportStatusAsync`. The connection is `WeatherProviderConnection`.
- **Charger:** `AddGleanvoltChargerProvider<T>` and an `IChargerSource`.
  - Its `Capabilities` are the charger's current range and phases. They are sent in every hello.
  - `ReadAsync` returns a `ChargerReading`. Throw when the charger can't be read.
  - `SetCurrentAsync(amps, …)` and `SetChargingAllowedAsync(allowed, …)` carry out Gleanvolt's commands. Throw when
    the charger refuses.
  - The SDK answers every request, reports how each command ended, and makes one call to the charger at a time.
  - The connection is `ChargerProviderConnection`.
- **Grid price** and **inverter:** `AddGleanvoltGridPriceProvider<T>` and `AddGleanvoltInverterProvider<T>`. Most
  plugins of these kinds use the hosting packages below instead.

### The hosting packages

Most plugins are built on a **hosting package**, which does more than the bare client. All are MIT and on nuget.org,
released with the SDK.

- **`Gleanvolt.Plugins.Hosting`** is the host every kind shares. Each kind's package below brings it along. It gives a
  plugin:
  - its configuration and saved settings;
  - its own page, which Gleanvolt shows and guards;
  - the waiting view while it is not paired, and a frame policy that follows the pairing;
  - `Words` for its texts.
- **`Gleanvolt.Devices.Hosting`** holds what device plugins share: `DeviceAddress`, `LanScan`, `ModbusDevice`,
  `DeviceRecorder` and the recording section for testers, and the register snapshot. The charger and inverter
  packages bring it along with its namespace in scope. For a charger plugin, `using Gleanvolt.Chargers;` reaches them
  too, and the search result is called `FoundCharger` there (`FoundDevice` in the shared package).
- **`Gleanvolt.Chargers.Hosting`**, for a charger. Its namespace is `Gleanvolt.Chargers`, and it brings the shared
  host's namespace, `Gleanvolt.Plugins`, into scope. The plugin writes:
  - a `PluginCharger`: its capabilities, a read, and the two commands;
  - a page in the shared `PluginFrame`, with the charger's address and port and its own search;
  - a `Program.cs` that names it.

  Its README shows a whole plugin in four files.
- **`Gleanvolt.Inverters.Hosting`**, for an inverter. The plugin writes:
  - a `PluginInverter`: its features, the device it describes, a read, the two commands, and the failsafe and its
    stop;
  - a page in the shared `PluginFrame`;
  - a `Program.cs`.

  It keeps what must survive a crash in `DeviceStateStore`. It can offer a register snapshot by registering an
  `IRegisterSnapshotSource`. The SolaX and Huawei plugins in
  [gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters) are built on it.
- **`Gleanvolt.Cars.Hosting`**, for a car. See [A car plugin on `Gleanvolt.Cars.Hosting`](#a-car-plugin-on-gleanvoltcarshosting).
- **`Gleanvolt.Feeds.Hosting`**, for a data feed: weather, solar forecast, tariff or grid price. Start it with
  `FeedPluginHost.CreateWeatherBuilder<TFeed>`, `CreateSolarForecastBuilder<TFeed>`, `CreateTariffBuilder<TFeed>` or
  `CreateGridPriceBuilder<TFeed>`. The plugin implements a `PluginFeed` (its source, status and last publish). Its page is a
  `FeedFrame` in the shared host. The namespace is `Gleanvolt.Feeds`.

**Talking Modbus.** `Gleanvolt.Modbus` (MIT) is a Modbus TCP client. It sends one request at a time, spaced out. It
drops the connection after any failed exchange, skips late replies, and reconnects with a backoff. A plugin for a
Modbus device should use it rather than NModbus directly.

**Samples.** Two complete plugins send fixed data:
[`gleanvolt-feeds/tariff-sample`](https://github.com/mpospisil/gleanvolt-feeds/tree/main/tariff-sample) sends a tariff
pattern, and [`gleanvolt-feeds/solar-sample`](https://github.com/mpospisil/gleanvolt-feeds/tree/main/solar-sample)
sends a sunny bell curve. Don't run either against a Gleanvolt in real use: Gleanvolt acts on what they send.

**Versions.** The SDK packages have Gleanvolt's version number and are released with it. Whether a plugin and a
Gleanvolt work together depends on the kind's contract major version (see [Contract versions](#contract-versions)),
not on the package version. A plugin built against an older SDK keeps working with a newer Gleanvolt of the same
major, and the other way round.

**Secrets.** A plugin that holds an account (a password, a session's cookies, an API key) keeps it with
`services.AddGleanvoltProviderSecrets(directory)` and `IProviderSecretStore`.

- `Read`, `Write` and `Delete` work by name. Each name holds one text value.
- On Linux and macOS a value is a file that only the plugin's user can read and write (`0600`). It is in a directory
  only that user can enter (`0700`). It is not encrypted.
- On Windows the value is encrypted with DPAPI for the current user.
- Every write replaces the old value in one step.
- A name is a plain file name (letters, digits, `.`, `-`, `_`), so no name can point outside the directory.
- `IsEncrypted` says which protection applies, so the plugin can tell its owner.

Give the directory a volume of its own. Keep it out of backups and shares that you wouldn't give the password to.

## Testing without Gleanvolt

`Gleanvolt.Providers.Testing` (MIT) plays Gleanvolt's side, so a unit test can run a plugin with no Gleanvolt and,
for some kinds, no device.

**A charger plugin.** `ChargerTestHub` is a charger hub on a loopback port. It speaks the charger kind as Gleanvolt
does. The plugin connects to it with the ordinary SDK: `hub.Configure(options)` gives it the address and the token.
The test then reads the charger and sends commands:

```csharp
await using var hub = await ChargerTestHub.StartAsync();
// ... start the plugin with hub.Configure(options) ...
await hub.WaitForHelloAsync();
var reading = await hub.ReadAsync();          // RefreshRequested → Publish
var done = await hub.SetCurrentAsync(10);     // SetCurrent → CommandDone
```

- Every reading is checked by `ChargerReadingRules` in the contracts. These are the limits Gleanvolt uses to refuse a
  reading. A reading that breaks them fails the read, with each problem listed.
- The hello is checked as Gleanvolt checks it. The capabilities are checked against the hub's `Limits` by
  `ChargerLimitsRules`.
- The first plugin is remembered until `hub.Forget()`.
- `hub.LastRefusal` says why a hello was refused.
- Gleanvolt's own safeguards (the change threshold, the current limit, dry run) are not in the test hub. They belong
  to Gleanvolt, and a plugin carries out what it is sent.

For a whole charger plugin, `PluginHarness` runs it, and `FakeModbusServer` stands in for a Modbus charger.

**An inverter plugin.** `InverterPluginHarness` runs it, and `ReplayModbusClient` replays a register snapshot.

**A car plugin.** `VehicleTestHub` and `CarPluginHarness` (see
[A car plugin on `Gleanvolt.Cars.Hosting`](#a-car-plugin-on-gleanvoltcarshosting)).

**A grid price plugin.** `GridPriceDataRules.Check` applies Gleanvolt's rules to the data.

## The token

A plugin connects with a **token**: a secret string that lets it in.

- There is one token for all plugins. The owner makes it under **Settings → Plugins** with **Make a token**.
- Gleanvolt keeps it in its secret store, like the API keys.
- Settings shows it masked, with **Reveal** and **Copy**, to a signed-in owner. Without a web login it is never shown.
- A new token disconnects every plugin. Each one needs the new token, or, if it was paired, the owner accepts it
  again (see [Pairing](#pairing)).
- The token is separate from the web password and the API keys.
- The token lets a plugin connect to any hub. The hub decides which kind of data it can publish.

Usually nobody copies the token by hand. A plugin started without one asks Gleanvolt for it, and the owner presses
**Accept**. Copying the token as `Gleanvolt:Token` still works, and it wins over pairing.

**On the wire.** The token goes in the header `Authorization: Bearer <token>`. A WebSocket client in a browser can't
set headers, so the token is also accepted as `access_token` in the query string. A wrong or missing token gets `401`
before any connection is made.

## Pairing

**Pairing** is how a plugin gets the token without anybody copying it. A plugin that starts without a token does not
stop. It looks for Gleanvolt, sends a **pairing request**, and gets the token when the owner presses **Accept** in
Gleanvolt. The order of installation does not matter. The token is the same shared token; pairing only delivers it.
Pairing is in the SDK, so every kind has it.

**Where the token comes from**, in this order:

1. `Gleanvolt:Token` in the plugin's configuration (environment, command line, user secrets). It wins over pairing.
   This suits a scripted install, or an owner who prefers to copy the token. Such a plugin never sends a pairing
   request. With no `Gleanvolt:Endpoint` it connects to `http://localhost:8090`.
2. The token a pairing delivered. It is kept in the plugin's secret store as `gleanvolt-token`, together with the
   address it was accepted at (`gleanvolt-endpoint`).
3. Neither: the plugin pairs.

**What the plugin does without a token.**

- It makes a pairing secret: 32 random bytes, kept in its secret store as `gleanvolt-pairing-secret`, so it stays the
  same after a restart.
- From the secret it derives a six-digit **code**, such as `482 193`.
- It looks for Gleanvolt in this order: `Gleanvolt:Endpoint` if set, then `http://localhost:8090`, then every
  `_gleanvolt._tcp` service that answers an mDNS search. It sends the pairing request to the first that takes it.
- It tries again with a backoff of up to a minute. It logs this once at Information, then at Debug. It never exits
  and never fills its log while Gleanvolt is away.
- While it waits, its own page shows only a read-only view: its name, its state, the code and its own addresses.
  Every other path answers `403`. The code and the state are also in its log.

**The pairing request** is two plain HTTP calls to Gleanvolt. They work without the token (`AllowAnonymous`).
`PairingPaths`, `PairingKnock`, `PairingTicket`, `PairingCollect`, `PairingAnswer` and `PairingSecret` in
`Gleanvolt.Providers.Contracts` describe them. They also derive the code the same way on both sides.

| Call | Body | Answer |
| --- | --- | --- |
| `POST /providers/pairing` | `PairingKnock`: `hubPath` (the kind's hub, e.g. `/providers/charger`), `providerId`, `name`, `version`, `pageUrl` (or null), `secretHash` | `{"requestId":"…"}`; `400` for a wrong field or a hub path that is no kind's; `413` over 4 KiB; `429` over the rate limit |
| `POST /providers/pairing/{requestId}/collect` | `PairingCollect`: `secret`, the secret whose hash was sent in the request | `PairingAnswer`: `state` is `waiting`, `accepted` (with `token`), `rejected` or `unknown`; `400` for a body that is not JSON, or a missing or too long secret; `413` over 4 KiB |

- The secret hash is SHA-256 of the UTF-8 secret, in base64url without padding.
- The code is the first four bytes of the hash, read as a big-endian number, modulo 10^6, in two groups of three
  digits.
- Only the hash travels in the request. So a program that sees the request cannot collect the token: the token goes
  only to whoever holds the secret.
- A wrong secret gets `unknown`, the same answer as a request that doesn't exist.
- The answer carries only the token. The plugin saves the address it sent the request to.

**Collecting.** A plugin collects every 3 seconds while it waits. `accepted` is given once; then the request is gone.
`unknown` means one of these: Gleanvolt restarted (the list is kept in memory), the request expired, or another copy
of the same plugin on the same address replaced it. The plugin then sends a new request after a backoff (2 seconds,
doubling up to a minute). Only the owner's answer resets the backoff. The plugin logs this once at Information, then at
Debug. A request refused with `400` is logged once at Warning, with the status.

**Accepting.** **Settings → Plugins** lists each waiting plugin with its name, id, address (or *This machine*), code,
**Accept** and **Reject**. The setup wizard's **Finish** step lists the same requests under the charger.

- **Accept** gives the plugin the shared token. If there is no token yet, Accept makes one. A token in use is reused.
  So an owner whose plugins all pair never needs the token step.
- **Reject** removes the request. The plugin is told, shows it on its page, and asks again after an hour or after a
  restart.

**Accepting needs no login.** Gleanvolt's web login is optional. An install without a password can still pair: anyone
who can open Gleanvolt can accept a waiting plugin, on Settings and in the wizard, signed in or not. Settings still
shows the token itself only to a signed-in owner. Setting a password closes this. On a network shared with other
people, set one.

**Telling a real plugin from a copy.**

- A request from a loopback address comes from a plugin on the same machine. It is listed as *This machine* and needs
  no check: nothing on the network can send a loopback request. With host networking, which every documented setup
  uses, all plugins on the same device send from loopback.
- A request from any other address shows the source address, the code, and a hint. The owner opens the plugin's own
  page at its own address, or reads its log. Then the owner checks two things: that the code matches, **and** that the
  address Gleanvolt shows is one the plugin's page lists.
- A computer on the network that answers the mDNS search can pass a request on. The code then matches, and only the
  address tells it apart.
- A plugin on another device than Gleanvolt should set `Gleanvolt:Endpoint`.
- Gleanvolt never links to the page address a request carries before the plugin is accepted. A copy could send its
  own page, which would confirm itself.
- On a Docker bridge network the addresses will not match (Docker's gateway against a `172.x` address). Only the code
  can be checked there.

**Accept is turned off**, with the reason shown, for a request that:

- has the same plugin id as a request from another address. Two plugins can't both be that one: reject the one you
  don't know;
- is for a kind that is turned off;
- is for a kind that remembers its plugin (charger, inverter, car, grid price) while Gleanvolt remembers another
  plugin of that kind. The token would be handed over for a connection that is then refused. Forget the remembered
  one first.

**After pairing.**

- The plugin talks only to the address that accepted it. It does not search mDNS again, so the token is never sent to
  whatever else answers as `_gleanvolt._tcp`. The search is used only for pairing.
- A configured `Gleanvolt:Endpoint` wins over the saved address. The connection uses the configured endpoint, else the
  paired one, else `http://localhost:8090`.
- **Gleanvolt moved.** A paired plugin does not search again. So when Gleanvolt's address changes (a new DHCP lease,
  say), set `Gleanvolt:Endpoint`; the plugin keeps its token.
- **To unpair,** delete `gleanvolt-token` and `gleanvolt-endpoint` from the plugin's data directory, or make a new
  token in Gleanvolt.

**A new token.** Making a new token closes every connection.

- A plugin whose token came from pairing gets `401`. It deletes the token and its saved address, and waits again: the
  owner accepts each plugin again.
- A plugin with `Gleanvolt:Token` in its configuration doesn't. It logs and tries again as before.
- **Forget** on a charger does not unpair it.

## The session

A **session** is one connection between a plugin and Gleanvolt:

1. The plugin connects to its kind's hub.
2. It calls `Hello` with its id, name, version, and the contract version it was built for.
3. Gleanvolt answers with a `Welcome`. Until a hello is accepted, every other call on the connection is refused.
4. The plugin publishes its data, whenever it likes and in reply to Gleanvolt's requests.
5. When the connection drops, or Gleanvolt isn't running or is restarting, the plugin keeps trying. It says hello
   again once connected: a reconnect is a new connection to Gleanvolt.

**One session per kind.** When the same plugin id reconnects, the new session replaces the old one, because a
reconnect can arrive before the old connection has timed out. A different plugin id is refused while one is
connected. The charger, inverter, car and grid price kinds go further and remember their plugin (see each kind).

**Refusals.** A refused hello gets a `Welcome` with `accepted: false`, a `reasonCode`, and a `reason` in English.
Gleanvolt then closes the connection. Wait before trying again: a refusal changes only when somebody changes a
setting. The SDK waits 5 minutes.

| `reasonCode` | Why |
| --- | --- |
| `disabled` | The owner hasn't turned the kind on. |
| `wrong-kind` | The connection was let in for another kind's hub. No longer sent, since one token serves every kind. |
| `contract-major` | The plugin speaks another major version of the contract. |
| `another-provider` | A different plugin is connected for this kind. For a kind that remembers its plugin, also any plugin other than the remembered one, connected or not. |
| `limits` | Charger only: the charger can't do what `ChargeControl` is set to. The reason names the setting. |
| `invalid` | The id or the name is missing or malformed. Or, for a charger, its capabilities make no sense. Or, for an inverter, the hello has no `inverter` part. |

**Goodbye.** Before Gleanvolt closes a session itself, it sends `Goodbye(reasonCode, reason)`:

- `disabled`: the kind was turned off;
- `replaced`: a newer connection of the same plugin replaced this one;
- `token-replaced`: the owner made a new token, which closes every kind's session;
- `forgotten`: the owner pressed **Forget** (for a kind that remembers its plugin).

**Settings → Plugins** shows the last refused hello of each kind since Gleanvolt started, with its reason, until one is
accepted. The API's `GET /api/providers` has it as `lastRefusal`.

**Requests.** Gleanvolt never waits for a plugin inside a call. When it wants fresh data, it sends a request with an
id. The plugin answers with an ordinary publish that quotes that id. A request with no answer within 2 minutes shows as
"did not answer" on Settings. Nothing else changes. (The charger, inverter, car and weather kinds have shorter time
limits, given in their sections.)

**Status.** `ReportStatus({ healthy, message, needsOwner })` tells the owner how the plugin is doing, for example that
its own source is down. It is shown next to the session.

- Set `needsOwner` with `healthy: false` when only the owner can fix it: an expired login, a consent screen, a code
  sent by email.
- For the car, this shows the sign-in band on every page and sets the Home Assistant **Car feed** entity to
  `NeedsOwner`.
- `needsOwner` needs tariff or solar-forecast 1.1 or later. An older Gleanvolt ignores it.

**The status in the viewer's language** (tariff, solar-forecast and vehicle 1.3 or later). One status goes to every
viewer, and each viewer may use Gleanvolt in English or Czech. So a plugin can't translate the status for the reader.
Instead, say what happened with a `code`, which Gleanvolt puts in its own words, and put any detail in `messages`, one
text per language:

```json
{
  "healthy": false, "needsOwner": true,
  "code": "needs-sign-in",
  "messages": { "en": "The account changed.", "cs": "Účet se změnil." },
  "message": "The account changed. Sign in again on the plugin's page."
}
```

| `code` | What Gleanvolt says (English) |
| --- | --- |
| `not-set-up` | the account isn't entered yet; enter it on the plugin's page |
| `not-set-up`, from a charger plugin | the charger isn't set up yet; set it up on the plugin's page |
| `needs-sign-in` | sign in on the plugin's page |
| `needs-code` | enter the code you were sent, on the plugin's page |
| `unreachable` | its service can't be reached |
| `rate-limited` | its service is limiting requests; it tries again later |
| `refused` | its service refused the account or the request |
| `service-changed` | its service answered in a way it doesn't understand; it may need an update |

- **With a code Gleanvolt knows,** it shows its own words, then the detail from `messages` in the viewer's language.
  `message` isn't shown. It is the whole sentence in English for an older Gleanvolt, which ignores `code` and
  `messages`.
- **Without a code,** or with one Gleanvolt doesn't know, it shows `messages` in the viewer's language, or `message`.
- `messages` is keyed by language tag: `en`, `cs`, or with a region, `cs-CZ`. Gleanvolt picks the viewer's tag, then
  its language, then `en`, then `message`.
- Gleanvolt keeps at most 16 languages of 1 000 characters each. It drops a key that isn't a language tag, or an empty
  text, without refusing the status.
- `GET /api/v1/providers` returns `statusCode` and `statusText` (the English, as Gleanvolt words it) beside
  `statusMessage`. In `statusText`, "the plugin's page" reads "the provider's page", except in the charger's
  `not-set-up`.

## The plugin's own page

A plugin that needs the owner serves its own web page. For example, the owner signs in to an account there, enters a
code sent by email, or sets a device's address. Gleanvolt shows the page but draws none of it. The protocol carries no
sign-in messages: the page belongs entirely to the plugin.

**Saying where it is.** The hello's optional `pageUrl` is the page's address: absolute, `http` or `https`. With the
SDK, set `options.PageUrl`. An address that is not `http` or `https` is refused as `invalid`. `pageUrl` needs tariff
1.2, solar-forecast 1.2 or vehicle 1.1 or later. An older Gleanvolt ignores it.

**A plugin on Gleanvolt's machine** may say `http://localhost:<port>/`.

- When it connected from a loopback address and its `pageUrl` is a loopback one, Gleanvolt changes the host name. It
  uses the name the browser opened Gleanvolt at, and keeps the page's port. For example: `http://gleanvolt.local:8096/`
  for a browser at `http://gleanvolt.local:8090`, and `http://192.168.2.7:8096/` for one at the address.
- This is needed because `localhost` would be the viewer's own machine. Another name than Gleanvolt's would make the
  page a third party in the frame (see below).
- The status and the API still show the `pageUrl` as sent.
- A loopback `pageUrl` from a plugin on another machine is left alone: it means that machine's browser.

**Where the owner sees it.**

- For a car plugin, **Settings → Car** shows the page in a frame under *Battery level*, with an **Open in a new tab**
  link beside it.
- **Settings → Plugins** links to the page of each kind's plugin that has one.
- Both show the page only while the plugin is connected.

### The ticket

The browser reaches the plugin directly, so anyone on the network could open the page's address. On a page with a
*Sign in* button, pressing it again and again is how a car account gets locked. So Gleanvolt guards the page with a
**ticket**: a short-lived signed value.

The frame and the link point at Gleanvolt's own `/external/<kind>/page`, behind the web login. That address redirects
to `pageUrl` with three query parameters added:

| Parameter | Value |
| --- | --- |
| `gvticket` | `<expiry>.<signature>`: the expiry in Unix seconds, and HMAC-SHA256 of `gleanvolt-page-ticket/v1\n<providerId>\n<expiry>` under the provider token, in base64url without padding. Valid for 2 minutes. |
| `theme` | `auto` (follow the browser's `prefers-color-scheme`, as Gleanvolt does), `light` or `dark`. Gleanvolt sends `auto` today. |
| `culture` | The viewer's language in Gleanvolt, e.g. `en` or `cs`. |

The ticket is never in a Gleanvolt page's HTML. A ticket for one plugin opens no other plugin's page.
`ProviderPage.CreateTicket` and `VerifyTicket` in `Gleanvolt.Providers.Contracts` implement it for a .NET plugin.

**Checking it, with the SDK.** `app.UseGleanvoltProviderPage()` in the plugin's ASP.NET Core app guards everything
after it:

- A request with a valid ticket is let through. It gets the plugin's own cookie, `gleanvolt-page-<providerId>`, valid
  for 8 hours, so a reload works without Gleanvolt.
- A request with that cookie is let through.
- Anything else gets `403`.
- The page needs no login of its own.

**The ticket is taken out of the address.** On a top-level navigation (`Sec-Fetch-Dest: document`, or a browser that
sends no `Sec-Fetch-Dest`), a `GET` or `HEAD` with a valid ticket gets the cookie and a `302` to the same path and
query without `gvticket`. For example, `/?gvticket=…&theme=auto&culture=cs` becomes `/?theme=auto&culture=cs`.

- The address bar then holds nothing that expires. A reload or a later bookmark opens the page with the cookie. Once
  the cookie has expired too, it goes to Gleanvolt for a new ticket.
- `theme`, `culture` and the page's own parameters stay, in their order.
- Inside a frame (any other `Sec-Fetch-Dest`) the ticket stays in the address. A cross-site frame over `http` can't
  keep the `Lax` cookie, so that request needs the ticket.

**A direct visit.** A paired plugin answers a plain page visit with no ticket (a `GET` or `HEAD` that accepts HTML,
such as a bookmark or a typed address) with a `302` to Gleanvolt's `/external/<kind>/page`.

- After the web login, that comes back with a ticket. The login returns the browser to the page.
- The address it redirects to is the Gleanvolt the plugin connects to. For a Gleanvolt on the same machine, it uses
  the host name the browser used for the plugin.
- When the browser reaches Gleanvolt by another name than the plugin does (a container, a reverse proxy), set
  `Gleanvolt:BrowserUrl` on the plugin, e.g. `http://gleanvolt.local:8090`. It must be an absolute `http` or `https`
  address, or empty for none. Anything else stops the plugin at start. Only its scheme, host and port are used; a
  path is ignored.

**In Gleanvolt's frame** the page is opened with a ticket, so it isn't redirected. A reload in the frame after the
cookie has expired has no ticket. It is redirected like any visit: the frame goes to Gleanvolt's
`/external/<kind>/page` and comes back with a new ticket.

**No redirect loops.** Only a request with no ticket is redirected. A request with a ticket, even a bad one, gets
`403` and never another redirect. So a wrong address can't make the browser bounce between Gleanvolt and the plugin.
An unpaired plugin shows its waiting view instead. A request that can't be a page visit (`POST`, a script, an image)
still gets `403`.

**Paths that need no ticket**, because nothing of the owner's is in them:

- files with an extension (stylesheets, scripts, images) fetched with `GET`;
- Blazor's `/_framework`, `/_content` and `/_blazor`. The Blazor connection is safe without a ticket, because an
  interactive component can start only from markers the server put into a page, and that page needed the ticket.

A plugin whose page posts forms keeps the ticket in the form's address, because the cookie may not be sent in the
frame (see below).

**Known limits:**

- The page's address must be reachable from the **browser**, not just from Gleanvolt. A plugin in a container
  publishes its port to the network and sets `pageUrl` to the network address.
- If Gleanvolt is opened over HTTPS, the browser blocks an `http://` page as mixed content, in the frame and through
  the redirect. Use **Open in a new tab**, or serve the page over HTTPS too.
- A page that wants to be framed must not send `X-Frame-Options`, or a `frame-ancestors` that leaves Gleanvolt out.
  Another port is another origin. ASP.NET Core sends both by default on a Blazor page: `SAMEORIGIN` from antiforgery,
  and `frame-ancestors 'self'` from interactive server rendering. The Volkswagen and OpenWeather plugins turn off the
  first and set the second with the SDK's `ProviderPageFraming.Sources(endpoint, configured)`. Gleanvolt sends no CSP
  today, so nothing on its side blocks the frame.
- In the frame, a page on another host than Gleanvolt's (another IP address, not just another port) is a third
  party. Browsers send its cookie there only over HTTPS (`SameSite=None; Secure`). So an `http` page on another host
  works for as long as the ticket does, and a reload inside the frame may answer `403`. Opening the page again from
  Gleanvolt brings a new ticket. On the same host, the cookie works over `http`.
- The direct-visit redirect goes by **kind**, and Gleanvolt serves one plugin's page per kind: the one attached for
  it. A paired plugin that isn't that one (a second car plugin, refused because another holds the kind) sends the
  browser to the other plugin's page. A paired plugin that is disconnected sends it to Gleanvolt's bare `404`, since
  Gleanvolt shows a page only while its plugin is connected.
- A browser that blocks the plugin's cookie, but not Gleanvolt's, ends in "too many redirects" on a direct visit. The
  ticket is taken out of the address, and without the cookie the clean address goes back to Gleanvolt.

## Shipped plugins

These are the plugins that exist today. A **shipped** plugin is one that Gleanvolt's compose files and deploy scripts
know how to run. The others you start yourself, as their README shows. Each plugin is released from its own
repository, on its own tags, not with Gleanvolt. So a fix to a plugin needs no Gleanvolt release. A plugin's
version is not Gleanvolt's: it keeps working with any Gleanvolt that speaks its contract's major version. A Gleanvolt
that doesn't is refused at the hello (`contract-major`).

| Repository | Shipped | Not shipped | Kind |
| --- | --- | --- | --- |
| [gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters) | `solax-inverter`, `huawei-inverter` | | inverter |
| [gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers) | `solax`, `huawei`, `goe`, `shelly` | `alfen` (not released yet) | charger |
| [gleanvolt-cars](https://github.com/mpospisil/gleanvolt-cars) | `volkswagen`, `skoda`, `vwgroup` | | vehicle |
| [gleanvolt-feeds](https://github.com/mpospisil/gleanvolt-feeds) | `openweather` (weather), `spotovky` (grid price) | `pvpc` (grid price) | weather, grid price |
| [gleanvolt-tesla](https://github.com/mpospisil/gleanvolt-tesla) | | `tesla` (car), `tesla-wallconnector` (charger), both not released yet | vehicle, charger |

The samples in gleanvolt-feeds and gleanvolt-cars are not shipped. gleanvolt-tesla shows that a plugin can live in a
repository of its own.

How to run a shipped plugin (its Docker image, compose profile, port and version setting, or its release zip) is in
[deploy/README.md](../deploy/README.md#shipped-plugins). Each plugin's README has its own commands.

A plugin's page needs no address of its own in either case. The plugin says `http://localhost:<port>/`, and Gleanvolt
sends the browser to it under the name the browser opened Gleanvolt at (see
[The plugin's own page](#the-plugins-own-page)).

## Contract versions

Each kind has a **major** and a **minor** version. A plugin sends the version it was built for in its hello.

- A different major is refused.
- A different minor is accepted. A Gleanvolt ignores what it doesn't know, and the `Welcome` says which version
  Gleanvolt speaks.

| Kind | Major | Minor |
| --- | --- | --- |
| `tariff` | 1 | 4 |
| `solar-forecast` | 1 | 3 |
| `vehicle` | 1 | 3 |
| `weather` | 1 | 0 |
| `charger` | 1 | 1 |
| `grid-price` | 1 | 0 |
| `inverter` | 1 | 0 |

What a minor adds is said where it matters, for example "`pageUrl` needs vehicle 1.1 or later".

## The tariff kind

Hub: `/providers/tariff`.

**`Hello(hello)` → `TariffWelcome`.** Besides the common fields, the welcome carries the installation's IANA
`timeZone` (e.g. `Europe/Prague`) and its `currency`. That is the ISO 4217 code every price must be in
(`Tariff:Currency`).

**`Publish(data)` → `PublishResult`.** Replaces the tariff Gleanvolt holds, if the data passes every check. If any
check fails, nothing changes, and the result lists every problem in English.

```json
{
  "issuedAt": "2026-11-15T09:00:00Z",
  "inReplyTo": { "value": "6f1c…" },
  "currency": "CZK",
  "windows": [
    { "start": "2026-11-14T23:00:00Z", "end": "2026-11-15T05:00:00Z", "rate": "low",  "pricePerKwh": 2.10, "exportPricePerKwh": 1.20 },
    { "start": "2026-11-15T05:00:00Z", "end": "2026-11-15T12:00:00Z", "rate": "high", "pricePerKwh": null }
  ]
}
```

- `inReplyTo` quotes the request this answers, or is `null` when the publish was not asked for.
- `rate` is `low` or `high`.
- `pricePerKwh` is that window's own price, or `null` for the owner's shared low or high price from Settings.
- `exportPricePerKwh` (optional, tariff 1.4 or later) is what a kWh exported in that window earns. `null` means the
  owner's low or high export price from Settings. Gleanvolt uses it when the owner prices export from the tariff
  (**Fixed** export pricing). When a grid price plugin prices export, it is ignored.

The data must meet these rules:

- At least one window, and at most 1000.
- `currency` equals the welcome's `currency`.
- Every time is in UTC (`Z` or `+00:00`).
- Each window ends at least 5 minutes after it starts.
- Windows are in order and touch: each starts where the one before ends. There are no gaps and no overlaps.
  Gleanvolt doesn't guess a rate for a gap.
- The windows cover the moment they are published, and end no more than 7 days ahead.
- Prices may be negative.
- Neighbouring windows on the same rate **and at the same price** (import and export) are joined. So sending hourly or
  quarter-hour slots is fine. Neighbours on the same rate **at different prices** are refused. (Every tariff source in
  Gleanvolt promises that no two neighbours share a rate. So per-slot spot prices belong in the grid price kind.)

**`RefreshRequested(request)`**, from Gleanvolt, asks for fresh data. Answer with `Publish`, with `inReplyTo` set to
`request.id`. Gleanvolt asks once an hour while External is selected. Also publish, without being asked, whenever your
data changes.

**What Gleanvolt does with it.** The windows become the tariff. They are used for:

- the Overview's tariff line;
- the `Low tariff`, `Tariff change` and `Grid price` entities in Home Assistant;
- `GET /api/v1/tariff`;
- the *low tariff only* options of the charging modes.

They are saved in `external-tariff.json` beside `tariff.json`, so a restart of Gleanvolt keeps them. After a
disconnect or a restart, the windows still count until the last one ends. After that, there is no tariff restriction
until the plugin publishes again.

## The grid price kind

Hub: `/providers/grid-price`. A plugin of this kind publishes what a kWh **bought** from the grid costs the owner, and
what a kWh **sold** to it earns. It does this slot by slot, up to days ahead.

- Gleanvolt keeps every slot in its energy database.
- The Energy page shows the export price and what the export earned.
- Grid export control acts on the export price.
- There is no built-in source. The kind is on once a plugin has been accepted under **Settings → Plugins**. That
  plugin, such as the one for spotovky.cz, knows where the prices come from and what the owner's terms are.

There is no alias for the old `export-price` kind: a plugin of that kind has to move to `grid-price` and be paired
again.

**`Hello(hello)` → `GridPriceWelcome`.** Besides the common fields, the welcome carries the installation's IANA
`timeZone` and its `currency`. That is the ISO 4217 code every price must be in (`Tariff:Currency`, the setting the
tariff uses).

**`Publish(data)` → `PublishResult`.** Offers slots. If any check fails, nothing is stored, and the result lists every
problem in English.

```json
{
  "issuedAt": "2026-12-10T09:00:00Z",
  "inReplyTo": { "value": "6f1c…" },
  "currency": "CZK",
  "slots": [
    { "start": "2026-12-10T09:00:00Z", "end": "2026-12-10T09:15:00Z",
      "import": { "spotPerKwh": 2.31, "finalPerKwh": 2.71 },
      "export": { "spotPerKwh": 2.31, "finalPerKwh": 2.01 } },
    { "start": "2026-12-10T09:15:00Z", "end": "2026-12-10T09:30:00Z",
      "import": null,
      "export": { "spotPerKwh": -0.12, "finalPerKwh": -0.42 } }
  ]
}
```

- Each direction is either `null`, when the plugin does not price it, or a pair of prices in the welcome's currency.
  Either price may be negative.
  - `spotPerKwh` is the raw market price, without fees, distribution or tax.
  - `finalPerKwh` is the price on the owner's terms, as the plugin knows them.
- **Import final is before distribution.** Gleanvolt keeps the low and high tariff times. For a spot customer it adds
  the tariff's price as distribution. So a plugin sends the spot price plus the supplier's fee. It never sends the HDO
  times or the distribution charge.
- **Or the whole energy price, with distribution 0.** In some markets the published price already includes the
  network tolls and charges (Spain's PVPC). There the plugin sends that price as import final, still without taxes.
  Its README tells the owner to set distribution to 0 for both low and high. Gleanvolt then adds nothing. Every
  plugin's README says which of the two its import final is.
- **Export final is what the owner is paid,** for example spot − fee. It is also zero in negative-price hours wherever
  the owner's terms say so.
- `inReplyTo` quotes the request this answers, or is `null` when the publish was not asked for.

The data must meet these rules:

- At least one slot, and at most 2000.
- `currency` equals the welcome's `currency`.
- Every time is in UTC (`Z` or `+00:00`).
- Each slot lasts at least 5 and at most 60 minutes.
- Every slot prices at least one direction.
- Slots are in order and do not overlap. **Gaps are allowed**: a stretch with no slot means "no price", and the
  Energy page shows it that way. (The tariff kind does not allow gaps.)
- No slot ends more than 7 days ahead, and none starts more than 7 days back.
- Every price's absolute value is at most 1 000 000.

**`RefreshRequested(request)`**, from Gleanvolt, asks for fresh prices. Answer with `Publish`, with `inReplyTo` set to
`request.id`. Publish after each accepted hello (the SDK's connection does this). Gleanvolt also asks once an hour.
Also publish, without being asked, whenever your prices change, for example when the owner edits their terms.

**One plugin at a time.** As for the charger and the car, the first plugin of this kind to be accepted owns the price
history. It keeps it until the owner forgets it on **Settings → Plugins**. A second one is turned away, because two plugins writing
the same slots would make the history depend on who published last.

**The merge rule.** Gleanvolt stores slots by their start time.

- A slot is skipped when any stored slot it overlaps has already ended.
- Otherwise it replaces, in both directions, every stored slot it overlaps.

So a later publish can fill a gap, but it never rewrites a price that was already recorded. Editing the terms changes
the future, not the past. Send everything you have, past and future: the merge rule keeps the history safe.

**What Gleanvolt does with it.** The slots are saved in the `grid_prices` table of the energy database. They are
deleted together with the energy rows (`EnergyMonitor:RetentionDays`).

- **The Energy page** gives each interval the time-weighted average export final price of the slots that overlap it.
  It multiplies that by the energy exported in the interval.
  - An interval that no slot covers, even in part, has no price and no earnings. Gleanvolt never guesses one.
  - A day with no export price at all hides the price columns.
  - The earnings are an estimate. The export is what the grid meter read, and a meter that misses a phase reads too
    little (see [UNMETERED_GRID_PHASE.md](UNMETERED_GRID_PHASE.md)).
- **Grid export control** compares the export final price with its minimum.
- **Import prices** are stored and served by `GET /api/v1/grid-prices`. Nothing acts on them yet.

To check your plugin against these rules in its tests, use `GridPriceDataRules.Check` in `Gleanvolt.Providers.Testing`.
`FeedPluginHost.CreateGridPriceBuilder` in `Gleanvolt.Feeds.Hosting` builds the host.

## The solar forecast kind

Hub: `/providers/solar-forecast`.

**`Hello(hello)` → `SolarForecastWelcome`.** Besides the common fields, the welcome carries the installation as
`site`, so it is not set up twice. Anything the owner has not entered is `null`.

```json
"site": {
  "latitude": 50.08, "longitude": 14.42,
  "installedKwp": 9.6,
  "azimuthDegrees": 180, "tiltDegrees": 35,
  "timeZone": "Europe/Prague"
}
```

`azimuthDegrees` is the compass direction the panels face: 0 north, 90 east, 180 south, 270 west. `tiltDegrees` is
measured from horizontal.

**`Publish(data)` → `PublishResult`.** Replaces the forecast Gleanvolt holds, if the data passes every check. If any
check fails, nothing changes, and the result lists the problems in English.

```json
{
  "issuedAt": "2026-11-15T09:00:00Z",
  "inReplyTo": null,
  "periods": [
    { "end": "2026-11-15T09:30:00Z", "length": "00:30:00", "powerWatts": 2100, "powerWattsP10": 1400, "powerWattsP90": 2600 },
    { "end": "2026-11-15T10:00:00Z", "length": "00:30:00", "powerWatts": 2600 }
  ]
}
```

- A period is the expected **average** power over the `length` before its `end`, as Solcast stamps its periods.
  `length` is a .NET `TimeSpan`: `"hh:mm:ss"`.
- `powerWatts` is the median (P50). `powerWattsP10` and `powerWattsP90` are optional. The Forecasted and Targeted modes
  plan on P10, and use P50 where P10 is missing.
- `issuedAt` is when the forecast was made. Gleanvolt judges the forecast's age by it, as it judges Solcast's by the
  time it was fetched. A forecast older than `ChargeControl:Forecast:StaleForecastAfter` is not planned on.

The data must meet these rules:

- At least one period, and at most 5000.
- Every time is in UTC (`Z` or `+00:00`).
- Each period is 5 to 60 minutes long.
- Periods are in order and don't overlap. Gaps are allowed, for example a night left out.
- Every power is a number of at least 0, and P10 ≤ P50 ≤ P90 where the bands are given.
- The last period ends after the moment of publishing, and no more than 14 days ahead.
- The highest P50 is at most 1.2 × the installed kWp, when Gleanvolt knows it.

Gleanvolt lists up to ten problems with single periods and counts the rest.

**`RefreshRequested(request)`**, from Gleanvolt, asks for a fresh forecast. Answer with `Publish`, with `inReplyTo` set
to `request.id`. Gleanvolt asks on the forecast refresh schedule (`Solcast:RefreshInterval`, 3 hours by default), not
during the night, and once when External is chosen. A request with no answer within 2 minutes shows on Settings. Also
publish, without being asked, whenever your forecast changes.

**`SiteChanged(site)`**, from Gleanvolt, says the installation changed while connected. Gleanvolt reads the
installation at start, so for now a change arrives as a new welcome after the restart.

**What Gleanvolt does with it.** The forecast replaces Solcast's everywhere:

- the Forecasted and Targeted plans;
- the Overview's forecast table and the Forecast page;
- the forecast entities in Home Assistant;
- `GET /api/v1/forecast`.

The line under the Overview's table, and `forecast` in `GET /api/v1/status`, say where the forecast came from. While
External is selected, Solcast is not called. After a disconnect the last forecast stays in use, and the Overview says
it is from a disconnected plugin. Gleanvolt does not switch back to Solcast by itself. Unlike the tariff, the forecast
is not kept across a restart of Gleanvolt: the plugin's publish after its hello replaces it.

## The vehicle kind

Hub: `/providers/vehicle`. A plugin of this kind reads the car and publishes what it says. So any car can be read
without new code in Gleanvolt: a Tesla over Bluetooth, a Hyundai or Kia cloud, an OBD dongle, a scraper of your own.
Gleanvolt has no car feed of its own. An installation that used an old built-in feed is moved to its plugin at the
first start.

The plugin accepted under **Settings → Plugins** is remembered (`ExternalProviders:vehicle:RememberedId`). It is the
car's feed, with no restart. `Vehicle:External:Enabled` is ignored.

**`Hello(hello)` → `VehicleWelcome`.** Besides the common fields, the welcome carries the car as Gleanvolt knows it,
as `car`. A plugin that serves one of several cars on an account picks the right one by it. Anything the owner
hasn't entered is empty or `null`.

```json
"car": {
  "id": "id4", "name": "Rosie",
  "make": "Volkswagen", "model": "ID.4",
  "batteryCapacityKWh": 77,
  "timeZone": "Europe/Prague"
}
```

The battery details (capacity, efficiency, phases, currents) stay in Gleanvolt's `Ev:Vehicles[0]`. A plugin never
supplies them.

The welcome also carries `session` (vehicle 1.2 or later): whether Gleanvolt has a charging session open when the
plugin says hello. It is `null` from an older Gleanvolt.

```json
"session": { "open": true, "since": "2026-11-16T22:53:55+00:00", "mode": "FastNoBattery" }
```

**`Publish(reading)` → `PublishResult`.** Offers what the car last said about itself. It is stored if it passes every
check. If any check fails, nothing changes, and the result lists the problems in English.

```json
{
  "capturedAt": "2026-11-15T10:12:40+01:00",
  "inReplyTo": null,
  "socPercent": 64,
  "rangeMetres": 281000,
  "chargeTimeRemaining": "01:30:00",
  "chargeState": "charging",
  "plugState": "connected"
}
```

- `capturedAt` is required, with its offset. It is when **the car** produced the reading, not when the plugin sent it.
  Gleanvolt judges the reading's age by it.
- Everything else is optional. Missing means unknown, never zero.
- `chargeState` is `unknown`, `idle`, `charging` or `complete`.
- `plugState` is `unknown`, `disconnected` or `connected`.
- `chargeTimeRemaining` is a .NET `TimeSpan`: `"hh:mm:ss"`.

The reading must meet these rules:

- `capturedAt` is no more than 5 minutes ahead of Gleanvolt's clock and no older than 30 days.
- `capturedAt` isn't older than the reading Gleanvolt holds, from any feed. The same time is accepted: a car that
  hasn't reported since is a valid answer to a refresh.
- `socPercent` is 0 to 100, `rangeMetres` 0 to 2 000 000 (2 000 km), `chargeTimeRemaining` 0 to 48 hours.
- `chargeState` and `plugState` are values Gleanvolt knows.
- At least one of `socPercent`, `rangeMetres`, `chargeState` or `plugState` is there.

**Push, not poll.** Publish whenever the car has something new: plugging in, a charge starting or ending, a step in
the battery level. Gleanvolt doesn't ask on a clock.

**`RefreshRequested(request)`**, from Gleanvolt, comes only when a plan wants a fresh reading. Answer with `Publish`,
with `inReplyTo` set to `request.id`, within 60 seconds. Gleanvolt waits that long. Then it shows the feed as *didn't
answer* and keeps the last reading.

**`VehicleChanged(car)`**, from Gleanvolt, says the car changed while connected. Gleanvolt reads the car at start, so
for now a change arrives as a new welcome after the restart.

**`ChargingSessionChanged(session)`**, from Gleanvolt (vehicle 1.2 or later), says a charging session opened or
closed, or an open session's mode changed.

- A session is open while a charge mode other than Off runs, the charger sees the car, and the mode hasn't ended.
- `since` is when Gleanvolt saw it open. `mode` is the mode's name, for logs and display. New modes appear without a
  contract change, so don't make decisions based on it.
- Closed is `{"open": false}`.
- It is sent only on a change, and once more when a plugin attaches, so the state is never missed between the welcome
  and the attach.
- It goes only to a plugin that said hello with vehicle 1.2 or later.

What it is for: **a plugin that reads the car on a clock reads more often while a session is open.** The car reports
its own `charging` only once it has noticed, often minutes after the plug-in. The Volkswagen plugin reads every 5
minutes while a session is open and every 15 otherwise. It also reads at once when a session opens. With an older
Gleanvolt it falls back to the car's own charge state. In the .NET SDK, `VehicleProviderConnection.Session` holds the
session, and `SessionChanged` is raised when it changes.

**Read-only.** The kind carries no commands to the car: no start or stop, no target battery level, no wake-up.

**What Gleanvolt does with it.** The reading goes where every car feed's reading goes:

- the Overview's vehicle card ("via" the plugin's name);
- **Settings → System**;
- the Home Assistant vehicle entities and **Car feed**;
- `GET /api/v1/vehicle`;
- the conversion of a percentage target.

`vehicleSource` in `GET /api/v1/status` says `external` and the plugin's name. The reading is only advice: nothing
that writes to the charger or the inverter reads it. `Vehicle:MaxAge` and the refusal of percentage targets on a stale
reading apply as always.

The feed's health, as the Overview, Health and **Car feed** show it:

| Situation | Health |
| --- | --- |
| Connected, and the last reading was accepted | `Ok` |
| Connected, nothing sent yet; or the last reading was refused | `Degraded` |
| The plugin didn't answer a refresh within 60 seconds | `Degraded`, until its next accepted reading |
| `ReportStatus` with `healthy: false` | `Degraded` |
| `ReportStatus` with `healthy: false, needsOwner: true` | `NeedsOwner` |
| Waiting for a plugin, or disconnected | `Degraded`; the last reading stays and gets older |

There is no fallback to another feed while the plugin is away.

### A car plugin on `Gleanvolt.Cars.Hosting`

A car plugin references **`Gleanvolt.Cars.Hosting`** (MIT, on nuget.org with the SDK). It is the car's layer on the
shared plugin host. It brings starting before Gleanvolt, pairing, the guarded page and the saved settings. It adds:

- **`PluginCar`.** The plugin overrides one method, `FetchAsync(car, cancellationToken)`. It reads the car from its
  maker and returns a `VehicleReading`, or null when there is nothing new.
  - Many reasons to read can arrive at once: Gleanvolt's refresh, a session opening, the owner signing in. The maker
    is still asked only once, and never sooner than `MinimumTimeBetweenReads` after the last time.
  - A failure reports `unreachable`, and the next read may fix it. Override `OnFetchFailed` to do something else.
  - While the owner is needed, `Block(words, code)` (`needs-sign-in`, `needs-code`, `not-set-up`) stops every request
    until the page calls `Resume()`.
- **The clock** (`CarPoller`).
  - It reads once at start.
  - Then it reads every `PollInterval` (5 min) while Gleanvolt has a session open or the car says it is charging, and
    every `IdlePollInterval` (15 min) otherwise.
  - It reads at once when a session opens, or when the owner's sign-in resumes it.
  - Without Gleanvolt it still reads, so the plugin has a reading before the owner accepts it.
  - The three intervals are set as `<Section>:PollInterval`, `<Section>:IdlePollInterval` and
    `<Section>:MinimumTimeBetweenReads`.
- **`CarFrame`**, the page. It shows the status, a Gleanvolt section (Gleanvolt's car, and whether a session is open),
  then the plugin's own `ChildContent` and `Settings` (the account, the sign-in).
- **`CarPluginHost.CreateBuilder<TCar>(args, plugin)`** and **`Build`**, as `PluginHost` is for chargers.

There is no recording for testers, unlike for chargers. A car's service is a cloud account, and a recording would hold
its VIN and the owner's details. For tests, `Gleanvolt.Providers.Testing` has **`VehicleTestHub`** and
**`CarPluginHarness`**. The test hub welcomes with the car and the session, asks for readings, changes the car or the
session, and refuses a reading as Gleanvolt would. With them, a car plugin can be tested without Gleanvolt or the
maker.

## The weather kind

Hub: `/providers/weather`. A plugin of this kind reads the weather at the site and publishes it.

- It is the **current conditions**, not a forecast.
- Gleanvolt records them on a charging session when the session opens and when it closes.
- Nothing in charge control reads them.
- Gleanvolt has no weather source of its own. The OpenWeather plugin (`gleanvolt-feeds/openweather`) is the example
  to copy and the shipped one: OpenWeatherMap, with its own page for the key.

**`Hello(hello)` → `WeatherWelcome`.** Besides the common fields, the welcome carries where the site is, as `site`, so
the location is not set up twice. `latitude` and `longitude` are `null` when the owner has not entered them. Then
report `not-set-up` rather than guess a place.

```json
"site": { "latitude": 50.08, "longitude": 14.42, "timeZone": "Europe/Prague" }
```

**`Publish(data)` → `PublishResult`.** Offers a reading. It is kept if it passes every check. If any check fails,
nothing changes, and the result lists the problems in English.

```json
{
  "observedAt": "2026-11-17T08:50:00+00:00",
  "inReplyTo": null,
  "temperatureCelsius": 4.5,
  "pressurePascals": 101300,
  "humidityPercent": 80,
  "cloudsPercent": 40,
  "visibilityMetres": 10000,
  "condition": "Clouds",
  "conditionDescription": "scattered clouds",
  "sunrise": "2026-11-17T06:05:00+00:00",
  "sunset": "2026-11-17T15:12:00+00:00"
}
```

- Everything but `observedAt` is optional. Missing means unknown, never zero: a session records a missing cloud cover
  as unknown, not as a clear sky.
- **SI units**: °C, Pa (hPa × 100), %, metres. There is no unit option.
- `observedAt` is when the weather service observed it, not when the plugin sent it.
- `condition` and `conditionDescription` are in English, as the service gives them. Gleanvolt shows them as they are.
- `sunrise` and `sunset` are for the site's day.

The data must meet these rules:

- `observedAt` is no more than 5 minutes ahead of Gleanvolt's clock and no older than 3 hours.
- It is not older than the reading Gleanvolt holds. The same time is accepted: a service that has not observed again
  since is a valid answer.
- Temperature −90 to 60 °C. Pressure 85 000 to 110 000 Pa. Humidity and cloud cover 0 to 100 %. Visibility 0 to
  100 km.
- `condition` is at most 100 characters, `conditionDescription` at most 200.
- `sunset` is after `sunrise` when both are given.
- At least a temperature or a condition.

**`RefreshRequested(request)`**, from Gleanvolt, asks for the weather now. Answer with `Publish`, with `inReplyTo` set
to `request.id`, within 15 seconds (`Weather:ExternalRequestTimeout`).

- Gleanvolt asks when a charging session opens or closes, and when `GET /api/v1/forecast?weather=true` is called.
- It doesn't ask when it holds a reading it received in the last 10 minutes (`Weather:ExternalReadingMaxAge`).
- A plugin that read the weather a few minutes ago may answer with that reading. The OpenWeather plugin reads
  OpenWeatherMap at most once every 10 minutes.
- A request with no answer shows on Settings.

**`SiteChanged(site)`**, from Gleanvolt, says the site moved while connected. Gleanvolt reads the location at start, so
for now a change arrives as a new welcome after the restart.

**What Gleanvolt does with it.** A session is recorded with the reading: `WeatherAtStart`, `WeatherAtEnd`, sunrise and
sunset. They show on the Sessions pages and in `GET /api/v1/sessions`. `weatherSource` in `GET /api/v1/status` says
`external`, and `weatherConfigured` is `true` whether or not the plugin is connected. If the plugin is disconnected,
silent or refused, the session is recorded without the weather. There is nothing to fall back to.

## The charger kind

Hub: `/providers/charger`. A plugin of this kind **is** the EV charger's driver. It reads the charger when asked, and
carries out Gleanvolt's two commands. So Gleanvolt can control a new charger without a new Gleanvolt.

- Unlike most kinds, this one writes to a device.
- It is always on. Every charger is behind a plugin, and Gleanvolt has no address for the charger; the plugin has it.

**Gleanvolt keeps the safeguards on its side.** These rules hold whatever the plugin does:

- A new current is sent only when it differs by at least `ChargeControl:CurrentChangeThresholdAmps` from what the last
  reading said. It is never above the hello's `maxCurrentAmps`. It is never above a reading's `maxCurrentAmps` when the
  reading gives one.
- In `ChargeControl:DryRun` **no command is sent**. What would have been sent stands in for the charger's own values.
  The welcome says `dryRun`, for the plugin's page.
- A read that isn't answered in time, or is refused, means Gleanvolt couldn't read the charger. The poll reports
  **unknown**, never a car that is gone, and the control loop makes no decision on it.

**`Hello(hello)` → `ChargerWelcome`.** The hello carries what the charger can do, in `charger` (charger 1.1 or later):

```json
{
  "providerId": "huawei-scharger",
  "name": "Huawei SCharger 7KS",
  "version": "1.0.0",
  "contractMajor": 1,
  "contractMinor": 1,
  "charger": { "minCurrentAmps": 6, "maxCurrentAmps": 32, "phases": 1, "pauseCurrentAmps": 0, "canSwitchPhases": false }
}
```

- `minCurrentAmps` is 1 to 80.
- `maxCurrentAmps` is from the minimum to 80.
- `phases` is 1 to 3.
- `pauseCurrentAmps` is 0 or more, and below the minimum.
- Anything else is refused as `invalid`.
- A 1.0 plugin sends no `charger`. It is taken as 6 to 32 A on three phases.

Gleanvolt checks `ChargeControl` against these capabilities before it accepts the hello. A minimum below the charger's,
a maximum above it, or more phases than it supplies is refused with **`limits`**. The reason names the setting, for
example: `ChargeControl:Phases (3) is more than the Huawei SCharger 7KS charger supplies (1).` Change the setting (or
the plugin's capabilities) and let the plugin reconnect. `ChargerLimitsRules` in the contracts states the same check.

**The first plugin is remembered.** The first charger plugin Gleanvolt accepts is saved in the overrides file as
`ExternalCharger:PluginId`.

- From then on, any other plugin id is refused with `another-provider`, whether the remembered one is connected or
  not. A second plugin started by mistake, such as a sample, must not write to the charger.
- The same id reconnecting is accepted as always.
- To change plugins, stop the old one and press **Forget** beside it on **Settings → Plugins**. That closes its session
  if it is still connected. The next plugin to say hello is remembered.
- A refused plugin tries again 5 minutes later with the SDK's defaults.
- Setting `ExternalCharger__PluginId` in the environment pins a plugin. **Forget** then lasts only until the next start.

The `ChargerWelcome` adds to the common fields: the charge control's `limits` (`minCurrentAmps`, `maxCurrentAmps`,
`phases`, `nominalVoltage`), `dryRun`, and the installation's `timeZone`.

**`RefreshRequested(request)`**, from Gleanvolt, asks for the charger's state now. It comes on every poll of the
control loop, every few seconds while it runs.

- Answer with `Publish`, with `inReplyTo` set to `request.id`, within 5 seconds (`ExternalCharger:ReadTimeout`).
- Read the charger for each request. Don't answer from a cache.
- Also publish without being asked, for example when a car is plugged in.
- A reading received in the last 2 seconds (`ExternalCharger:ReadingMaxAge`) also serves the next read, unless a
  command was sent since.

**`Publish(reading)` → `PublishResult`.**

```json
{
  "readAt": "2026-11-22T10:15:02+01:00",
  "inReplyTo": { "value": "6f1c…" },
  "status": "charging",
  "powerWatts": 6900,
  "currentAmps": 10,
  "chargingAllowed": true,
  "maxCurrentAmps": 16,
  "mode": null
}
```

- `status` is OCPP 1.6's: `unknown`, `available`, `preparing`, `charging`, `suspendedEv`, `suspendedEvse`, `finishing`,
  `faulted`, `unavailable`.
  - **`suspendedEv` and `finishing` mean the car is done**, and are read that way.
  - A charger that stopped delivering because of a pause or a stop, by Gleanvolt or by itself, is `suspendedEvse`.
- `powerWatts` is what it delivers, all phases together, in **watts**.
- `currentAmps` is the active current as Gleanvolt last set it: **0 while the plugin holds a pause**.
- `chargingAllowed` is whether the charger is in the state a start puts it in, including a pause under a start.
- Without `currentAmps` or `chargingAllowed`, Gleanvolt makes no decision that needs it.
- `maxCurrentAmps` is the highest current the charger takes now, when it says.
- `mode` is the charger's own name for its mode, for display only.

The rules:

- `readAt` is no more than 5 minutes ahead of Gleanvolt's clock and no older than 1 minute.
- `status` is a known value.
- `powerWatts` is 0 to 100 000.
- `currentAmps` is 0 to 80.
- `maxCurrentAmps` is 6 to 80.
- `mode` is at most 50 characters.

**`SetCurrent(command)`**, from Gleanvolt: `{ "id": {…}, "amps": 10, "reason": "…" }`.

- A value below the charger's minimum (0, in practice) is a **pause**: the session stays open.
- A charger that takes nothing below 6 A pauses some other way (its start/stop switch) and remembers it. The next
  current of 6 A or more resumes, with the current set first.

**`SetChargingAllowed(command)`**, from Gleanvolt: `{ "id": {…}, "allowed": false, "reason": "…" }`. It lets the
charger charge, or stops it, whatever it was doing. It never changes the current. A start while paused stays paused.

**`CommandDone(result)`**, to Gleanvolt, after every command: `{ "inReplyTo": {…}, "succeeded": true }`, or
`"succeeded": false` with an `error` in English.

- Gleanvolt waits 10 seconds for it (`ExternalCharger:CommandTimeout`). A command not answered by then failed.
- Carry out commands one at a time and in order. A stop must not overtake the current change sent before it.

**Status.** Report anything that keeps the plugin from controlling the charger with `ReportStatus`. Add `needsOwner`
when only the owner can fix it: no address, a password the plugin can't send, a setting on the charger that fights the
control loop.

**When the charger is unavailable.** The charger becomes unavailable when one of these lasts 2 minutes
(`ChargeControl:ChargerUnavailableAfter`): no plugin connected, a refused hello, `healthy: false`, or reads that fail.

- Gleanvolt then suspends a running mode, releases the battery hold, and starts no mode.
- When the charger is back, the mode resumes by itself.
- So report `healthy: false` only for something that stops the charger being controlled. Report `healthy: true` again
  as soon as it is fixed.

See [When the charger is unavailable](CHARGE_CONTROL.md#when-the-charger-is-unavailable).

**What Gleanvolt does with it.** Everything: the Overview, the charging modes, sessions, Home Assistant. **Settings →
Plugins** shows the session, the remembered plugin with **Forget**, the last refusal, and links to the plugin's page.
There is no register snapshot.

## The inverter kind

Hub: `/providers/inverter`. A plugin of this kind **is** the inverter's driver. It reads the inverter on every poll,
and carries out the battery hold and grid export commands.

- One plugin per device: an inverter plugin and a charger plugin run side by side, even from one maker.
- The kind is always on. Gleanvolt has no inverter driver of its own. Without a plugin it reads nothing, and its plans
  don't act.
- Gleanvolt never sends the plugin an address, a unit id, a topology or a tuning value. Those are set on the plugin's
  own page.

**`Hello(hello)` → `InverterWelcome`.** The hello must carry `inverter`: what the inverter can do and what it is. A
hello without it is refused as `invalid`.

```json
{
  "providerId": "solax-inverter",
  "name": "SolaX inverter",
  "version": "1.0.0",
  "contractMajor": 1,
  "contractMinor": 0,
  "inverter": {
    "features": { "hasBatteryHold": true, "hasPhaseOutput": true, "hasExportControl": true },
    "device": { "driver": "solax", "model": "X3-Hybrid G4", "name": "", "host": "192.168.2.10", "port": 502, "unitId": 1 }
  }
}
```

- `device` is only reported, never acted on. Gleanvolt shows it, and the REST API's `/site` passes it on as `inverter`
  and `inverterDriver`.
- When the owner changes the device on the plugin's page, send it again with **`Describe(device)`**.
- The first inverter plugin is remembered (`ExternalProviders:inverter:RememberedId`). Any other is refused with
  `another-provider` until **Forget**, as for chargers.
- The welcome adds `dryRun` and `timeZone`.

**`RefreshRequested(request)`** comes on every poll (5 s). Read the inverter and answer with `Publish`, with
`inReplyTo` set, within 5 seconds (`ExternalInverter:ReadTimeout`). It is also Gleanvolt's heartbeat (see the
failsafe below).

**`Publish(reading)` → `PublishResult`.**

```json
{
  "readAt": "2026-12-08T10:15:02+01:00",
  "inReplyTo": { "value": "6f1c…" },
  "pvWatts": 4200,
  "gridWatts": -1500,
  "batteryWatts": -800,
  "batterySocPercent": 63,
  "outputPerPhase": { "l1": 1400, "l2": 1400, "l3": 1400 },
  "holdsExportOff": false
}
```

- `gridWatts` is positive when importing and negative when exporting.
- `batteryWatts` is positive when charging and negative when discharging.

The rules:

- `readAt` is no more than 5 minutes ahead of Gleanvolt's clock and no older than 1 minute.
- `pvWatts` is 0 to 1 000 000.
- `gridWatts`, `batteryWatts` and each phase are −1 000 000 to 1 000 000.
- `batterySocPercent` is 0 to 100.

`InverterReadingRules` in the contracts states them.

**`SetBatteryHold(command)`**: `{ "id": {…}, "hold": true, "activePowerTargetWatts": 0, "dryRun": false, "reason": "…" }`.
Answer with **`HoldDone`**: `held`, `activePowerTargetWatts`, `armedAt`, `wrote`, or an `error` in English.

**`SetExport(command)`**: `target` is `unchanged`, `on`, `off`, `release` or `maximum`, with `maximumWatts` where it
needs one, and `dryRun`. Answer with **`ExportDone`**: `exportOn`, `wrote`, `inverterAtZero`, `limitWatts`,
`readWatts`, `registerWatts`, `holdsExportOff`, or an `error` in English.

- In dry run, write nothing and answer what would have happened.
- Gleanvolt waits 10 seconds for either answer (`ExternalInverter:CommandTimeout`).

**The failsafe.** Whatever the plugin holds on the inverter must end by itself when Gleanvolt goes away. That is, when
no refresh has come for 2 minutes, and when the plugin stops.

- A hold that the inverter ends by itself (SolaX's timed command) only needs to not be renewed.
- A lasting setting (Huawei's maximum discharge power at 0) is written back.
- The .NET SDK calls `IInverterSource.GleanvoltWentQuietAsync` for this.

**When the inverter is unavailable.** When one of these lasts 2 minutes (`ExternalInverter:UnavailableAfter`): no
plugin, a refused hello, `healthy: false`, or reads that fail. Gleanvolt then suspends a running mode, releases the
battery hold, starts no mode, and the Overview says why. The mode resumes by itself when readings return.

## The protocol, for a client in another language

The hubs are [ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) hubs on Gleanvolt's
web port. They use the JSON hub protocol. Any SignalR client library works: there are official ones for JavaScript
and Java, and community ones for Python, Go and others. Without a library:

1. **Negotiate.** `POST http://<host>:8090/providers/tariff/negotiate?negotiateVersion=1` with the
   `Authorization: Bearer <token>` header. The answer contains a `connectionToken`.
2. **Connect.** Open a WebSocket to
   `ws://<host>:8090/providers/tariff?id=<connectionToken>&access_token=<token>`.
3. **Handshake.** Send `{"protocol":"json","version":1}` followed by the record separator `0x1E`. Gleanvolt answers
   `{}` + `0x1E`.
4. **Messages.** Every message is a JSON object followed by `0x1E`.
   - Call a hub method:
     `{"type":1,"invocationId":"1","target":"Hello","arguments":[{"providerId":"my-tariff","name":"My tariff","version":"1.0","contractMajor":1,"contractMinor":0}]}`
   - Its result comes back as `{"type":3,"invocationId":"1","result":{…}}`, or with `"error"` instead of `"result"`.
   - Gleanvolt calls the plugin with `{"type":1,"target":"RefreshRequested","arguments":[{"id":{"value":"…"},"requestedAt":"…"}]}`,
     and `Goodbye` the same way, with no `invocationId`: no answer is expected.
   - Pings are `{"type":6}`. Send one at least every 15 seconds while idle, and expect one from Gleanvolt. A
     connection that hears nothing for 30 seconds is closed.

- Property names are camelCase.
- Enums are strings (`"low"`), though numbers are read too.
- Times are ISO 8601.
- One message may be up to 1 MiB. A larger one closes the connection.

The hello may carry `"pageUrl":"http://…"` (see [The plugin's own page](#the-plugins-own-page)). A plugin in another
language checks the ticket itself, as described there.

The method names:

- on the hub: `Hello`, `ReportStatus`, `Publish`, `CommandDone` (charger), `Describe` (inverter), `HoldDone` and
  `ExportDone` (inverter);
- on the plugin: `RefreshRequested`, `SiteChanged` (solar forecast and weather), `VehicleChanged` and
  `ChargingSessionChanged` (vehicle), `SetCurrent` and `SetChargingAllowed` (charger), `SetBatteryHold` and
  `SetExport` (inverter), and `Goodbye`.

## How Gleanvolt handles it inside

These details are about Gleanvolt's side. A plugin writer can usually skip them.

**The waiting list for pairing.** Gleanvolt keeps each pairing request in memory only. It keeps the kind, the id, the
name, the version, the source address, the code and the time.

- It holds at most 16 requests. One more drops the oldest.
- A request expires after 15 minutes in which the plugin neither sent a request nor collected.
- One source address may send 10 requests a minute.
- A request from the same plugin id and the same address replaces the earlier one. This is because a container started
  without its data volume has a new secret each time.

**Framing after pairing.** The page's `frame-ancestors` follows the address in use.

- For a paired address it is any host on that address's port (`http://*:8090 https://*:8090`), as for a Gleanvolt on
  the same machine. The search found Gleanvolt at an IP address, while the owner's browser may open it at
  `gleanvolt.local`. The ticket still decides who sees the page.
- `Gleanvolt:FrameAncestors` wins when it is set.
- A configured endpoint keeps its own origin (`ProviderPageFraming.Sources(credentials, configured)`).
