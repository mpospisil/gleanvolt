---
name: gleanvolt-grid-price-plugin
description: Write a Gleanvolt grid price plugin for a country, market or supplier Gleanvolt has no prices for, check every price against the market's official publication, and hand it in as a pull request to gleanvolt-feeds. Takes a user who has never used .NET from working out what their contract really charges and pays, through finding an official price source and checking it slot by slot on a local Gleanvolt, to a tested plugin with fixtures for clock changes and negative prices. Use when the user wants grid prices, spot prices, a dynamic or hourly tariff, or an export (feed-in) price for a market Gleanvolt doesn't cover, or asks to write a grid price plugin.
compatibility: Needs a shell on a computer with internet access to github.com, nuget.org and ghcr.io, a GitHub account, and Docker for a local Gleanvolt to test against. Installs the .NET SDK and git if missing.
metadata:
  version: "1.0.0"
  gleanvolt-min: "1.5"
  homepage: https://github.com/mpospisil/gleanvolt
  manual: https://mpospisil.github.io/gleanvolt/latest/en/
---

# Write a grid price plugin for Gleanvolt

Gleanvolt is a self-hosted controller that charges an electric car from solar panels. It knows what a kWh bought
from the grid costs and what a kWh sold to it earns through a **grid price plugin**, a small separate program for one
market. Gleanvolt uses those prices to decide: the **price limit** keeps grid charging to slots at or under the
owner's limit, and **grid export control** switches export off in slots that pay less than the owner's minimum. A
wrong price is a wrong decision, so a grid price plugin is checked as carefully as a device driver.

The plugins live in [gleanvolt-feeds](https://github.com/mpospisil/gleanvolt-feeds), one folder each. Spotovky (the
Czech spot market) is the one to start from. You write a plugin for the user's market, check it against the
market's official publication, and open a **pull request** on `mpospisil/gleanvolt-feeds`. The maintainer reviews
and releases it; you release nothing. The user is probably not a developer: you do the technical work, and they
give you what only they can.

| The user gives | When |
|---|---|
| Their country, and their supplier and contract (its name, regulated or market-based) | Step 1 |
| A recent **bill**, or the hours and prices on it | Step 2 |
| A token or key for the price source, if it needs one, typed **on the plugin's page** | Step 6 |
| A look at the official price page at the moments you name, if you can't read it yourself | Step 6 |

Sources of truth, which this skill links to and doesn't replace:
[the grid price kind](https://github.com/mpospisil/gleanvolt/blob/main/docs/PROVIDERS.md#the-grid-price-kind) (the
contract and its rules),
the [Gleanvolt.Feeds.Hosting README](https://github.com/mpospisil/gleanvolt/blob/main/src/Gleanvolt.Feeds.Hosting/README.md)
(the package a feed plugin is built on), the manual's
[Prices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/) page (what the owner sets), and
`spotovky/` in gleanvolt-feeds. If they disagree with this skill, follow them and tell the user that the skill is out
of date.

Each step starts with its goal in one line. An experienced user can skim the rest, but **the order and the checks
are the same for everybody**.

## Rules

- **The order is fixed.** Covered already? → the contract → the source → set up → write → check against the
  official publication → the hard days → the repo's standard → pull request. **No pull request until step 6
  passes.**
- **Never a price the plugin made up.** No estimate, interpolation, average, a price carried over from yesterday, or a
  fee guessed for the owner. A slot the source hasn't published is sent with **no price**: Gleanvolt then treats it
  as unknown, so grid charging waits and export is off. An unknown price is safe; an invented one isn't.
- **Keep the export price's sign.** Gleanvolt's export control acts on it. A negative hour stays negative unless the
  owner's terms say it is paid as zero, and then the README says where the terms say so.
- **Test against a separate, local Gleanvolt, never the user's running one.** Gleanvolt accepts **one** grid price
  plugin: a second one is turned away, and a test plugin on the user's real Gleanvolt would write test prices into
  their price history, which is never rewritten. Its currency may not be the market's either. Step 6 starts a local
  one in Docker, and the plugin is pointed at it by address, never left to search the network.
- **Never type or ask for a token, API key or password.** A token for the price source is typed by the user on the
  plugin's own page (the plugin keeps it). Gleanvolt's web password is theirs to set in their browser.
- **Say what you will run before you run it,** especially `sudo`. If `sudo` asks for a password you can't type,
  give the user the complete commands to run in a terminal of their own, and wait. Never pipe a downloaded script
  into a shell.
- **Mind the Solcast quota.** A Gleanvolt started with the user's Solcast key spends one of their few daily calls each
  time it starts. The local Gleanvolt gets no Solcast key.

## 1. Is it covered already, or nearly?

*Goal: don't write a plugin that exists.*

Read the [gleanvolt-feeds README](https://github.com/mpospisil/gleanvolt-feeds#readme) table (both lists: the
plugins in the repo and those by other authors), and the open pull requests
(`gh pr list -R mpospisil/gleanvolt-feeds`).

- **The market is covered with the same kind of contract:** point the user to the plugin's README and the manual's
  [Prices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/) page; this skill is done.
- **The market is covered, but the user's terms differ** (another supplier's fee, a different export rule): extend
  that plugin, in its folder, instead of starting a new one. Steps 2–9 apply, to the change.
- **The user's prices are fixed** (the same every day, or a day/night rate): they need no plugin. Gleanvolt's tariff
  takes fixed import and export prices: the manual's
  [Grid tariff](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/grid-tariff/) page. This skill is done.
- **Someone has an open pull request for it:** tell the user; helping test that one is faster.
- **Otherwise:** a new plugin. Go on.

## 2. Understand the owner's contract

*Goal: know exactly what each price the plugin sends contains, before any code.*

Find it in official sources: the regulator's or the government's rules for a regulated tariff, the supplier's
published terms for a market contract. Then answer the two questions every grid price plugin answers, and write the
answers down. They go in the plugin's README.

**1. What does the import final price contain?** Gleanvolt adds the tariff's low/high **distribution** to the
plugin's import price for an owner on spot import. So there are two patterns:

| Pattern | The plugin sends | The owner sets distribution to | Example |
|---|---|---|---|
| **Before distribution** | the market price plus the supplier's fee | their distribution and other per-kWh charges | Spotovky (Czech spot) |
| **The whole energy price** | the published price, with network tolls and charges already in it | **0**, low and high | Spain's PVPC |

Taxes (VAT, electricity tax) are left out in both. If the published price fits neither pattern (part of the charges
in it, part not), stop and ask the maintainer. **Distribution counted twice or not at all is the classic mistake:**
the plugin's README and page say which pattern it follows and what the owner sets distribution to.

**2. What is the owner really paid for export?** Spot minus a fee, a regulated hourly price, a fixed price (no plugin
needed for that part), or nothing. Can it be negative? Is there a monthly cap, or netting against the bill, that a
price per slot can't show? Those become **known limitations** in the README, in plain words.

**Check it with the bill.** Take one hour or one day on the user's bill, work it through with the formula, and see
that it comes out at what they paid (before tax). If it doesn't, the formula is wrong: fix it here, not in step 6.

## 3. Find the price source

*Goal: an official source the plugin may use, and everything about it written down.*

Look in this order: the **official publisher** (the market operator, the transmission system operator, the
regulator), then the **supplier's own** published prices, then aggregators. An aggregator is fine if its terms
allow reuse and it is reliable (Spotovky reads spotovky.cz), but say why the official one wasn't used.

Fill in the worksheet in [references/price-source.md](references/price-source.md): every row, with how you checked
it. Read the source's **terms of use**: reuse must be allowed without a paid account, and the attribution it requires
goes into the README and `THIRD-PARTY-NOTICES.md`.

Two rows decide whether the plugin can work at all:

- **When tomorrow's prices are published.** The plugin polls around that time.
- **When the export price is published.** Gleanvolt's export control decides each slot with the price in hand. If
  the export price is **known only after the fact** (settled a day or a month later), the plugin can't give export
  control anything to act on. **Stop and ask the maintainer**: don't send an estimate instead.

Ask, too, whether the market's prices are per MWh (most market operators) or per kWh (Gleanvolt). Note it in the
worksheet. A factor of 1000 is the most common bug in a price plugin.

## 4. Set up this computer

*Goal: a machine that builds and tests the existing feed plugins, before you write anything new.*

1. **git**, and the **GitHub CLI** (`gh`) signed in to the user's account (`gh auth login`, which they complete in
   their browser).
2. The **.NET SDK** whose major version matches the plugins' `TargetFramework` (in the repo's
   `Directory.Build.props`: `net10.0` is .NET 10). Install it the way Microsoft's
   [install page](https://learn.microsoft.com/dotnet/core/install/) says for this OS. Say what you'll run before any
   `sudo`.
3. **Docker**, for the local Gleanvolt in step 6 (`docker version` answers).
4. **Fork and clone**: `gh repo fork mpospisil/gleanvolt-feeds --clone`, then a branch named for the plugin, for
   example `git switch -c pvpc`. (The maintainer works on a branch of the repo itself, without a fork.)
5. **Prove the machine works:** `dotnet test Gleanvolt.Feeds.slnx` from the repo root. Every test passes. If not,
   fix the setup now.

The SDK packages' version is pinned for the whole repo (`GleanvoltSdkVersion` in `Directory.Build.props`). Use it as
it is. If the plugin needs something newer, or a change to the grid price contract, ask in the pull request.

## 5. Start from Spotovky

*Goal: a plugin that reads the source, builds the slots, and passes its tests against recorded answers.*

Copy `spotovky/` and rename everything: the folder (`<name>`, lower-case, the market or the source), the `.slnx`,
the projects and namespaces (`Gleanvolt.Plugin.<Name>`, and `.Tests`), the classes, and the `PluginInfo` in
`Program.cs`: provider id, display name, configuration section, and the page port (step 8). Replace what is
Spotovky's: the client, the day model, the terms (`GridTerms`, the fees), the page's content and its texts.

Keep what every grid price plugin needs, adapting it:

- **Days in the market's time zone.** Read yesterday, today and tomorrow as the source's days, whatever
  Gleanvolt's zone; send every time in UTC.
- **Reads kept few.** A day is read at most every few minutes, and a complete past day never again.
- **Polling around the publication time** (Spotovky's `AfternoonPoller`), until tomorrow is complete.
- **A status for each failure:** `unreachable`, `rate-limited`, `service-changed`, and `not-set-up` for what only
  the owner can fix (a missing token, a currency the source doesn't price). With prices in hand and a failed read,
  keep sending what you have; with none, send nothing.
- **Publishing again when the owner changes a setting**, so new terms reach Gleanvolt at once.
- **The owner's settings on the plugin's page** (a token, a zone, a fee), saved by the package's settings, as
  Spotovky's fees and OpenWeather's key are.

The slots follow [the grid price kind's rules](https://github.com/mpospisil/gleanvolt/blob/main/docs/PROVIDERS.md#the-grid-price-kind):
5 to 60 minutes each, in order, gaps allowed, each pricing at least one direction, `import` or `export` `null` where
there's no price. Where import and export have different resolutions (an hourly tariff, a 15-minute market), use
the finer one and give each slot the price of the hour it falls in. Test every answer with `GridPriceDataRules.Check`
from `Gleanvolt.Providers.Testing`.

**The client's tests run against recorded real answers.** Save what the source returned (the user can download it
in a browser if the source needs their token) as fixtures under `tests/.../Fixtures/`, named with their date. Never
commit a token: take it out of any saved URL or header. `dotnet test` passes.

## 6. Check against the official publication

*Goal: prices that match what the market published, slot by slot, in Gleanvolt.*

**Start a local Gleanvolt** in Docker, in the market's time zone (for Spain, `Europe/Madrid`), on its own port and volume,
with no Solcast key. Look up the latest release's version first
(`gh release view -R mpospisil/gleanvolt --json tagName`), and use that tag without its `v`:

```sh
docker run -d --name gleanvolt-price-test -p 8190:8090 -e TZ=Europe/Madrid \
  -v gleanvolt-price-test:/app/data ghcr.io/mpospisil/gleanvolt:<version>
```

The user opens `http://localhost:8190`, sets a password in the setup wizard, and skips the devices. Gleanvolt runs
without an inverter or a charger. The currency follows the time zone (EUR for `Europe/Madrid`): check it on
**Settings → PV system**, and set the market's currency there if it differs. On **Settings → Forecast & prices**, set
import and export to **from the grid price plugin (spot)**, with the distribution step 2 decided, and a tariff
table (the manual's [Prices](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/export-price/) page).

**Run the plugin from source, pointed at it:**

```sh
dotnet run --project <name>/src/Gleanvolt.Plugin.<Name> -- --Gleanvolt:Endpoint=http://localhost:8190
```

and accept it under **Settings → Plugins**, after checking that the code there matches the one on the plugin's
page (the manual's [Plugins](https://mpospisil.github.io/gleanvolt/latest/en/setting-up/plugins/) page). If the
source needs a token, the user types it on the plugin's page now.

**Compare** at least six slots, spread over today and tomorrow, both directions, including the day's cheapest and
dearest. The three places to compare, at the same slot:

1. the **official page** the source publishes for people (not its API);
2. Gleanvolt's `GET http://localhost:8190/api/v1/grid-prices` (and the plugin's own page);
3. for one or two, the formula from step 2 worked by hand.

They match to the published precision. A factor of 1000, a price one hour off (time zone, or summer time), or a
sign flipped is a bug: fix it and compare again, every slot.

**Then check what Gleanvolt makes of them**, at
`GET http://localhost:8190/api/v1/grid-prices/timeline`: the prices as the owner's settings resolve them, which
are what the price limit and export control act on. For the same slots:

- `importFinalPerKwh` is the plugin's import price **plus the distribution** entered in Gleanvolt. With the
  whole-price pattern (distribution 0) the two are equal; if they differ by the distribution, it is counted twice.
- `exportFinalPerKwh` is the plugin's export price, **with its sign**. A negative slot stays negative here: that is
  the price export control compares with the owner's minimum, which is 0 by default, so export goes off.
- A slot the source hasn't published has no price at all, never zero.

The local Gleanvolt has no inverter, so its Grid export page makes no decision. Its export control is the owner's
inverter plugin's business, and acts on exactly these prices.

**Don't go on to step 7 until every compared slot matches.**

## 7. Record the hard days

*Goal: fixtures for the days that break price plugins.*

Add a fixture for each, with a test that asserts what the plugin sends:

| Day | What the test asserts |
|---|---|
| **The spring clock change** (a 23-hour day) | 23 hours of slots, none for the missing hour, times right in UTC |
| **The autumn clock change** (a 25-hour day) | 25 hours of slots, the repeated hour twice, in order, no overlap |
| **A day with negative prices** | the sign kept in both directions, as step 2 decided |
| **Tomorrow not published yet** | today sent, tomorrow absent, no error |
| **An error answer** (a 5xx, a 429, a changed format) | the right status; prices in hand still sent |

Use real answers where the source serves that day's history; write synthetic ones otherwise, shaped like the real
ones. The fixtures' `README.md` says which files are **real** and which **synthetic**, and what each proves.

## 8. Bring it up to the repo's standard

*Goal: a folder the maintainer can merge as it is.*

- **Page text in English and Czech:** `Resources/PageText.resx` and `PageText.cs.resx`, every string in both. Write
  plain Czech and say in the pull request that it needs checking. Other languages come later, all together.
- **The plugin's README**, in `spotovky/README.md`'s format. It includes:
  - the formulas;
  - **the import pattern** (before distribution, or the whole price with distribution 0) and exactly what the owner
    sets on Settings → Forecast & prices;
  - the settings;
  - when it reads;
  - each status;
  - the **known limitations** from step 2;
  - the source and its attribution;
  - how to run it.
- **The fixtures' README** (step 7).
- **`plugins.json`:** `{ "name": "<name>", "project": "<Name>", "section": "<Name>", "port": <port>, "kind": "feed",
  "winget": false }`. The page port is the next free one across **every** Gleanvolt plugin repo and their open pull
  requests, since they can run on one machine: read `plugins.json` in `mpospisil/gleanvolt-feeds`,
  `gleanvolt-inverters`, `gleanvolt-chargers` and `gleanvolt-cars`
  (`gh api repos/mpospisil/<repo>/contents/plugins.json -H "Accept: application/vnd.github.raw"`), and
  `gh pr list` in each.
- **The repo README:** a row in the plugins table, and in the images table.
- **`THIRD-PARTY-NOTICES.md`:** the price source and its terms.
- **`Gleanvolt.Feeds.slnx`** gets the plugin's two projects, and **`.github/workflows/ci.yml`** a line in each
  matrix, like the others. Without them CI stays green without ever building the plugin.
- `dotnet test Gleanvolt.Feeds.slnx` passes, the whole repo.

## 9. Open the pull request

*Goal: a pull request the maintainer can judge without asking.*

Commit (messages start with the plugin's name, `pvpc: …`, as the repo's history does), push to the user's fork, and
`gh pr create -R mpospisil/gleanvolt-feeds`. The description says:

- the market, the contract it serves, and the source (with its terms);
- the **import pattern** and what the owner sets distribution to;
- the export rule: the sign, and any cap or netting (the known limitations);
- what was compared with the official publication, on which days, and the result;
- which fixtures are real;
- anything the maintainer must decide.

Then tell the user it's in review, and that the maintainer releases it. Until then they can run the plugin they
built against their own Gleanvolt, once the test one is gone. Before you finish, remove the test Gleanvolt
(`docker rm -f gleanvolt-price-test` and `docker volume rm gleanvolt-price-test`) if the user agrees, and check that
nothing of the test reached their real Gleanvolt.

## When to stop and ask

- The source's terms don't allow reuse, or it needs a paid account.
- The export price is known only after the fact (step 3).
- The published price fits neither import pattern (step 2).
- The bill doesn't come out at the formula, and the user can't say why.
- The prices still don't match the official publication after two rounds of fixes: show the user what differs.
- The plugin needs a newer SDK than the repo pins, or a change to the grid price contract.
- The user wants to test on their running Gleanvolt, which already has a grid price plugin.
