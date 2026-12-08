# Gleanvolt.Devices.Hosting

What every Gleanvolt device plugin shares, charger or inverter, whoever writes it:

- `DeviceAddress`: the address the owner sets on the plugin's page, a host with an optional port.
- `LanScan`: the plugin's own search for its device, on its port, across a private network no larger than a /22.
  A probe the plugin writes says whether each answer is its device; it only reads.
- `ModbusDevice`: one Modbus TCP client for the current address and unit id, spaced and recorded, made anew when either
  changes. Built on [Gleanvolt.Modbus](https://www.nuget.org/packages/Gleanvolt.Modbus).
- `DeviceRecorder` and `RecordingSection`: every exchange with the device for 15 minutes, downloadable for an issue.
- `DeviceText`: the English and Czech words of those sections.

A plugin doesn't usually reference this package itself: `Gleanvolt.Chargers.Hosting` and `Gleanvolt.Inverters.Hosting`
bring it, and its namespace, with them.

MIT licensed.
