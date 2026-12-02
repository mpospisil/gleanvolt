# Plugin pages through Gleanvolt's port — design

Issue: [#505](https://github.com/mpospisil/gleanvolt/issues/505). Status: **agreed 2026-12-02, implementation
postponed.**

## Intent

The goal is to have as few TCP ports as possible that can clash with other software, and to remove the other
obstacles a plugin's own port puts in an owner's way. That matters most on the networks Gleanvolt is installed into:
a Raspberry Pi, a NAS running other home-server apps, and Windows PCs on a home LAN.

## Today

| Port | What |
| --- | --- |
| 8090 | Gleanvolt's web UI, API and provider hubs (`Web:Port`) |
| UDP 5353 | mDNS: `gleanvolt.local`, `_gleanvolt._tcp` |
| 8091 | Gleanvolt MCP server (separate repo and container) |
| 8095, 8101, 8102 | car plugins: Volkswagen, Škoda, VW Group |
| 8096 | OpenWeather feed plugin |
| 8097–8100 | charger plugins: Shelly, SolaX, Huawei, go-e |
| 8103–8105 | sample plugins |

Each plugin listens on `http://localhost:<its port>` (`PluginWebHost`, the `port` field in each repo's
`plugins.json`). It sends `pageUrl` in its hello. Gleanvolt's `/external/{kind}/page` redirects the browser
straight to that page with a short ticket (`ProviderPage`). For a loopback `pageUrl`, it swaps in the host the
browser used, so the redirect goes to `gleanvolt.local:8096`, for example.

What that costs owners:

- **Clashes.** 8096 is Jellyfin's default port, and Jellyfin is common on the NASes and home servers we target.
  8091 is Couchbase's admin port, and a few other apps use 8090. If its port is already taken, a plugin fails to
  start. Third-party authors have no rule for picking a port.
- **Phones can't open plugin pages by default.** The redirect to `gleanvolt.local:8096` fails while the plugin
  listens on localhost only. The fix today is `--Urls=http://0.0.0.0:<port>` for each plugin.
- **Windows asks about the firewall for each plugin program** once its port is opened to the network.
- **Each port is a separate origin.** That is why the following exist: `ProviderPageFraming` (`frame-ancestors`
  with `http://*:8090`), turning off `X-Frame-Options`, the ticket in the address, the SDK cookie, and the third-party
  cookie limit that makes a reload in the frame answer `403`.
- **If Gleanvolt is opened over HTTPS, an `http` plugin page is blocked** as mixed content.
- **Docker plugins must publish their port to the network.**

## Goals

- Only Gleanvolt's port (8090) and mDNS (5353) face the LAN, whatever plugins are installed.
- A plugin needs no fixed port, so plugin ports can't clash and authors need no port registry.
- A plugin page opens from any device that can open Gleanvolt, over HTTP or HTTPS, with no extra setting.
- No Windows firewall prompt for a plugin on Gleanvolt's machine.
- Either can be installed first, Gleanvolt or the plugin.

## Non-goals

- Changing 8090. It is in every bookmark, in the docs and in the mDNS announcement, and `Web:Port` already
  changes it.
- Moving the MCP server (8091) under 8090. That could come later, separately.
- Plugins in another VLAN or on a guest network that Gleanvolt can't reach. They don't work today either.

## Anti-goals

- A first run that needs a firewall rule or a port number before the owner sees the pairing code. That is the
  moment owners give up.
- Breaking plugins that are already released (1.4 on .deb and winget) before they are rebuilt.
- Gleanvolt becoming an open proxy. It forwards only to plugins it knows about.

## Approaches

| | What | Trade-off |
| --- | --- | --- |
| A | Renumber the plugins into a reserved, collision-checked block, and publish a registry for authors | About a day of work. It avoids only the clashes we know about, and every other obstacle above stays. |
| **B (chosen)** | Gleanvolt passes each plugin page through 8090 at `/plugins/<providerId>/`. Plugins take any free port. | Removes plugin ports from the LAN, along with the framing, ticket, cookie and mixed-content problems. Costs a pass-through including WebSockets, path-base support in the plugin host, and a contract bump. |
| C | Run plugins inside Gleanvolt | Undoes the separate MIT plugin repos decided in #438. |

A later option on top of B: carry the page's requests back over the connection the plugin already holds open to
Gleanvolt (a reverse tunnel). Then a plugin on another device would need no incoming port, firewall rule or Docker
publish either. It is postponed until someone needs it: we would maintain a tunnel that also carries Blazor's live
connection, and Microsoft has samples for this but no finished package.

The owner picked B.

## Design

### The pass-through

- Gleanvolt maps `/plugins/{providerId}/{**rest}` and forwards it to the plugin's page, including WebSocket
  upgrades, which carry the Blazor circuit. This is the builder's call; the expected choice is YARP's
  `IHttpForwarder`, since it handles both.
- The owner must be signed in to Gleanvolt to use it. In setup mode it follows the same rule as the rest of the
  UI.
- Each forwarded request carries a short signed header that proves it came from Gleanvolt. It is made with
  `ProviderPage.Sign` under the provider token, for a new purpose such as `gleanvolt-page-proxy/v1`. The plugin
  accepts page requests only with that header (or a ticket, below). It needs no cookie and no login of its own.
- Gleanvolt also sends `X-Forwarded-Prefix: /plugins/<providerId>`, `X-Forwarded-Host` and `X-Forwarded-Proto`,
  and keeps the theme and culture parameters it already adds.
- Gleanvolt forwards only to a provider that is connected now, or, before pairing, one that is knocking from
  loopback (below). It forwards only to the address that provider reported. Anything else answers a plain page
  saying the plugin isn't connected.
- `/external/{kind}/page` stays. For a provider with the capability below, it redirects to
  `/plugins/<providerId>/`, so existing links and the Settings frames keep working.

### Where the plugin listens

- **Default:** `http://127.0.0.1:0` and `http://[::1]:0`, so the operating system picks a free port. Loopback
  only, so Windows shows no firewall prompt.
- **When Gleanvolt is on another device:** the plugin listens on all interfaces, still with port 0 unless `Urls`
  says otherwise. It does so when its configured or stored (`gleanvolt-endpoint`) Gleanvolt address isn't
  loopback.
  - It accepts page requests only from that Gleanvolt's address with a valid header. Its own loopback stays open
    for the waiting page.
- **`Urls` still overrides both.** Docker on a bridge network sets a fixed port to publish. A developer can keep
  a fixed one too: the `launchSettings.json` ports stay.
- **The plugin reports its real port in its hello.** It reads the actual port after Kestrel starts
  (`IServerAddressesFeature`) and sends it as `pageUrl`: `http://127.0.0.1:<port>/` on loopback, or
  `http://0.0.0.0:<port>/` when it listens on every interface.
  - Gleanvolt resolves a wildcard or loopback host to the address the connection came from.
  - An explicit `PageUrl` in configuration wins, for Docker with NAT.
  - A plugin may get a different port after a restart. That's fine, because it reports its address again on
    every connect.

### Pairing and the waiting page

- **A plugin on Gleanvolt's machine** (the knock comes from loopback) puts its waiting-page address in the knock.
  **Settings → Plugins** shows that page, with its pairing code, through the pass-through. The page comes from
  the same machine, so comparing the codes still means something.
- **A plugin on another device:** Gleanvolt doesn't show its waiting page. Whoever knocked serves that page, so it
  would prove nothing. The owner reads the code where the plugin runs: its log (journal, `docker logs`, console
  window), or its waiting page opened on that device itself. The log line for the code also prints that page's
  address.

### Compatibility

- A plugin built on the new SDK adds a hello capability, `page-proxy`. `ProviderHello.Capabilities` exists and is
  empty today.
- Without that capability, Gleanvolt keeps today's direct redirect with a ticket. Released plugins keep working
  until they are rebuilt.
- Each kind's contract gets a minor bump. An older Gleanvolt ignores the capability, so a new plugin pointed at an
  old Gleanvolt should keep its fixed `Urls` until Gleanvolt is updated. The release notes say so.
- Once no released plugin depends on the old path, `ProviderPageFraming`, the SDK cookie and the loopback host swap
  can go. That cleanup is a separate later step.

### Port 8090

- It stays. When it's already in use, Gleanvolt logs one clear message naming the port, `Web:Port`, and the fix,
  and the manual's troubleshooting page gets a matching row. Today this surfaces as Kestrel's generic "address
  already in use".

## Affected areas

- **Gleanvolt:**
  - `Gleanvolt.Providers.Server`: the pass-through route, resolving the forward address, the redirect from
    `/external/{kind}/page`.
  - The pairing knock: the waiting-page address for loopback knocks.
  - `Settings → Plugins`: showing the waiting page.
- **SDK:**
  - `Gleanvolt.Plugins.Hosting/PluginWebHost`: the default port-0 listeners, interface selection, path base from
    `X-Forwarded-Prefix`, reporting the real port.
  - `Gleanvolt.Providers.Client`: the proxy-header check beside the ticket, the `page-proxy` capability.
  - `Gleanvolt.Providers.Contracts`: the signing purpose, the knock field, the minor bumps.
- **Plugin repos** (gleanvolt-chargers, gleanvolt-cars, gleanvolt-feeds):
  - Rebuild on the new SDK.
  - The `port` in `plugins.json` becomes only the Docker or developer default, or goes.
  - Check that each page uses relative links, so it works under a path base.
- **gleanvolt-plugin-release:** the .deb units and winget configs stop setting `Urls`.
- **Docs:**
  - `PROVIDERS.md`: the page section and known limits.
  - The manual's en and cs pages that mention plugin ports (weather, charger, troubleshooting, Windows).
  - `DOCKER.md` and `NAS.md`.
  - `DECISIONS.md`: a record when this is built.

## Left to the builder

- The pass-through library (YARP expected) and how it is registered.
- How the plugin switches to listening on every interface after it first pairs with a Gleanvolt on another device.
  Either restart its web host in-process, or ask the owner to restart it, with a status message. Restarting in-process
  is preferred.
- The exact header name and lifetime of the proxy signature.
- The not-connected page, in en and cs (through resources, like the rest of the UI).
