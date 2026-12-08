# Gleanvolt.Inverters.Hosting

Write a solar inverter plugin for [Gleanvolt](https://github.com/mpospisil/gleanvolt) in your own repository. Gleanvolt
reads the inverter on every poll and decides when to hold the home battery and when to switch grid export; your plugin
reads the inverter and carries out those two commands. This package is everything else: the host, the connection, the
page Gleanvolt frames (guarded by Gleanvolt's ticket, in English and Czech), saved settings, a state store for what the
driver must remember across restarts, and, from
[`Gleanvolt.Devices.Hosting`](https://www.nuget.org/packages/Gleanvolt.Devices.Hosting), helpers for the inverter's
address, a LAN search, a Modbus device, a register snapshot and a recording for testers. The plugins in
[gleanvolt-inverters](https://github.com/mpospisil/gleanvolt-inverters) (SolaX, Huawei SUN2000) are built on it; read
one of them first.

`using Gleanvolt.Inverters;` is all a plugin needs: the package puts `Gleanvolt.Plugins` and
`Gleanvolt.Devices.Hosting` in scope for you.

## What a plugin writes

- `Program.cs`: a `PluginInfo` (provider id, name, configuration section, the page's port, and the inverter's own port,
  502 for Modbus TCP), `PluginHost.CreateBuilder<MyInverter>(args, plugin)`, its own services (a `ModbusDevice` on
  `PluginSettings.Address` and `PluginSettings.UnitId`), and `PluginHost.Build(builder).Run()`.
- `MyInverter : PluginInverter`: `Features` and `Device` (sent in the hello; call `RaiseDeviceChanged()` when the owner
  changes the address), `ReadAsync`, `SetBatteryHoldAsync`, `SetExportAsync`, and the failsafe.
- A page: `<PluginFrame>` with the plugin's own address and search sections in `Settings`.

## The rules

- **A command with `DryRun` writes nothing** to the inverter. Its result says what would have been done.
- **What the plugin holds must end on its own if Gleanvolt goes away.** `GleanvoltWentQuietAsync` is called after 2
  minutes without a refresh from Gleanvolt; `StopAsync` when the plugin stops, after the connection has finished the
  command in hand and will run no other. A hold the inverter does not end by itself is released in both.
- **Keep what must survive a crash in `DeviceStateStore`**, such as the original limit a hold overwrote, so the next
  start can put it back. `Set` returns false when the value could not be kept: then don't change the inverter. `Get`
  throws when a value is kept but can't be read; on Windows values are sealed for the user the plugin runs as, so
  run it as the same user throughout.
- A feature the inverter lacks is never asked for: Gleanvolt reads `Features`.

Offer a register snapshot by registering an `IRegisterSnapshotSource`: the page then shows its section, and
`/snapshot` downloads it. Test with `Gleanvolt.Providers.Testing`: `InverterPluginHarness`, `InverterTestHub`,
`FakeModbusServer` and `ReplayModbusClient`.

MIT licensed.
