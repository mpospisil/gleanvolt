# Supported PV systems

Gleanvolt talks to no device itself. It needs an **inverter plugin** and a **charger plugin**, and works with any
inverter and charger that have one:

- inverters: [gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters#the-plugins);
- EV chargers: [gleanvolt-chargers](https://github.com/mpospisil/gleanvolt-chargers#the-plugins).

Each list has the plugins, the models with their status, and a setup page for each device. *Supported* means one
thing: **the device answers what its plugin reads, with the meaning the plugin expects.** No plugin for yours? See
[Add your own device](https://mpospisil.github.io/gleanvolt/latest/en/devices/add-your-own/).

## Status

| Status | What it means |
|---|---|
| **Verified** | Run on a real installation |
| **Expected** | Built from the manufacturer's or the community's documentation, not yet run on one. Read the plugin's notes |
| **Readings only** | Gleanvolt reads the device, but the battery hold doesn't exist on it |
| **Not supported** | A different register map, or registers that mean something else |

Register addresses can differ between firmware revisions, so **every write stays off or in dry run until you have
checked the readings against the device's own display.**

## What Gleanvolt needs

**From the inverter:** solar power, the grid meter (import and export), the home battery's power and state of charge,
and, for the battery hold, a way to stop the battery discharging. Without a grid meter every surplus is wrong.

**From the charger:** its status, its power, and a way to set the current, start and stop. What Gleanvolt keeps for
every charger (the safeguards, the limits, availability) is on [Your charger](CHARGER_SETUP.md#what-gleanvolt-checks).

## Connecting

- **Not sure of the address?** Each plugin's page has a search for its own device. See
  [Finding your devices](DISCOVERY.md).
- **Modbus devices usually answer on port 502**, so a reachability check passes even with the inverter's and the
  charger's addresses swapped. Check the readings, not only the connection.
- **One program per device.** Many devices accept one Modbus client; switch off Home Assistant's integration or evcc
  for a device Gleanvolt controls.

## Help the list grow

If you run Gleanvolt on anything other than a verified device, an issue on the plugin's repository with the model, the
**first few characters** of its serial number (never the whole serial), the firmware versions (DSP and ARM where the
device has both), which readings match the device's own display, and whether the battery hold did what its dry-run log said,
turns *Expected* into *Verified*. Each plugin's page records what it reads (a register snapshot or a recording) for
that: the plugin's README says when to take one.

## Sources

- [wills106/homeassistant-solax-modbus](https://github.com/wills106/homeassistant-solax-modbus) —
  `plugin_solax.py` (inverter families and register gating), `plugin_solax_ev_charger.py` (charger
  families), and its [Modbus adaptor setup](https://homeassistant-solax-modbus.readthedocs.io/en/latest/modbus-adaptor-setup/) page
- [Discussion #1776 — X3 Hybrid G4 Pro (GEN6) and remote control](https://github.com/wills106/homeassistant-solax-modbus/discussions/1776)
- [Discussion #349 — SolaX EV Charger](https://github.com/wills106/homeassistant-solax-modbus/discussions/349)
- [SolaX Hybrid X1/X3 G4 Modbus TCP/RTU protocol V3.21](https://www.gbc-solino.cz/files/uploads/FAQ%20SolaX/Hybrid-X1X3-G4-ModbusTCPRTU-V3.21-English_0622-public-version.pdf)
- [SolaX X1/X3-HAC user manual](https://www.solaxpower.com/uploads/file/x1-x3-hac-series-user-manual-en.pdf)
- [evcc discussion #7996 — SolaX Hybrid G4 Modbus](https://github.com/evcc-io/evcc/discussions/7996)
- Huawei's *Solar Inverter Modbus Interface Definitions*, and evcc's
  [`huawei-sun2000-hybrid.yaml` and `huawei-emma.yaml`](https://github.com/evcc-io/evcc/tree/master/templates/definition/meter)
  (MIT)
- Huawei's *Northbound Modbus-TCP Interconnection Protocol for AC Chargers* V1.0 (2023-08-04), attached to
  [bolliy/ioBroker.sun2000#171](https://github.com/bolliy/ioBroker.sun2000/issues/171) and
  [evcc discussion #8985](https://github.com/evcc-io/evcc/discussions/8985)
- [goecharger/go-eCharger-API-v2](https://github.com/goecharger/go-eCharger-API-v2) — the HTTP API and its
  key list
- [Dražice inverters](https://www.dzd.cz/fotovoltaika-drazice/stridace), the
  [IN.HYBRID COMPACT PRO datasheet](https://www.dzd.cz/images/sortiment/in-hybrid-compact-pro/PL-stridace-inhybrid-compact-pro-cz.pdf),
  and SolaX's [X3-HYB G4 PRO page](https://www.solaxpower.com/our-products/x3-hyb-g4-pro.html) it was compared with
