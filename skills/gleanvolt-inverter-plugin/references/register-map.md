# The register map worksheet

Fill this in during step 3, before writing the driver. Keep it in the pull request's description, or in the plugin
folder's README if it helps the next person. Every row has a source.

## Where to look, in order

1. **The manufacturer's Modbus document** for this model and firmware. Search the vendor's download area for
   "Modbus", "protocol", "interface definition", "third-party EMS". Note its title and version.
2. **Open-source projects that already read this model:** [evcc](https://github.com/evcc-io/evcc)
   (`templates/definition/meter/*.yaml`, which also lists the port and the unit id), Home Assistant integrations,
   Python libraries for the brand. Note the file and the commit or release.
3. **Forum reports** from owners, for quirks: a register that needs repeating, a firmware that moved something.

Where sources disagree, write both and let the device decide in step 6.

## What Gleanvolt needs

| Value | Gleanvolt's unit and sign | Required |
|---|---|---|
| Solar power | W, 0 or more | Yes |
| Grid power | W, **positive importing**, negative exporting | Yes |
| Battery power | W, **positive charging**, negative discharging | Yes, if there's a battery |
| State of charge | %, 0–100 | Yes, if there's a battery |
| Output per phase (L1, L2, L3) | W | Only if the inverter has it (`HasPhaseOutput`) |
| Model name | text, to recognise the family | Yes (the probe and the page) |
| Serial number | text | Read only to remove it from snapshots |
| Battery hold register(s) | see below | Only for `HasBatteryHold` |
| Export limit register(s) | see below | Only for `HasExportControl` |

## One row per register

| Value | Address | Input or holding | Type (U16, S16, U32, S32, string) | Words, order | Scale | Device's sign | Source |
|---|---|---|---|---|---|---|---|
| Grid power | 0x0000 | input | S32 | 2, high word first | 1 W | + = export | Vendor doc v1.2, table 5 |

The example row is a format, not a real register.

## For each write

| | Battery hold | Export off |
|---|---|---|
| Register(s) and values written | | |
| Timed (ends by itself, and after how long) or lasting | | |
| The original value: where it's read from | | |
| How it's put back | | |
| An on/off switch the limit or hold needs (some inverters ignore an export limit unless a separate "limit enabled" register is on), and its original state | | |
| Quirks (repeat needed, settle time, a mode to set first) | | |
| Source | | |
