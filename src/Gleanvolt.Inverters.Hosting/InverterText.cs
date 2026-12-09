using Gleanvolt.Providers.Contracts.Inverter;

namespace Gleanvolt.Inverters;

/// <summary>The inverter page's own words and statuses, in English and Czech. The device sections' are <see cref="DeviceText"/>.</summary>
public static class InverterText
{
    // The status line.
    public static readonly Words StatusWaiting = new("Waiting for Gleanvolt to ask.", "Čeká se, až se Gleanvolt zeptá.");
    public static readonly Words StatusReading = new("Reading the inverter.", "Střídač se čte.");
    public static readonly Words StatusNotReading = new("Not reading the inverter.", "Střídač se nečte.");
    public static readonly Words NoAddress = new(
        "There is no address for the inverter: enter it on this page.",
        "Chybí adresa střídače: zadejte ji na této stránce.");
    public static readonly Words Unreachable = new("The inverter could not be reached: {0}", "Střídač není dostupný: {0}");

    // Gleanvolt.
    public static readonly Words Gleanvolt = HostText.Gleanvolt;
    public static readonly Words NotConnected = HostText.NotConnected;
    public static readonly Words DryRun = new(
        "Gleanvolt is in dry run: it reads the inverter, and the plugin writes nothing to it.",
        "Gleanvolt je ve zkušebním režimu (dry run): střídač čte a plugin do něj nic nezapisuje.");
    public static readonly Words TokenFromConfiguration = HostText.TokenFromConfiguration;
    public static readonly Words TokenFromPairing = HostText.TokenFromPairing;

    // What the inverter can do, and the device Gleanvolt is told about.
    public static readonly Words InverterCan = new("This inverter", "Tento střídač");
    public static readonly Words BatteryHold = new("holds the battery", "drží baterii");
    public static readonly Words PhaseOutput = new("reports each phase", "hlásí jednotlivé fáze");
    public static readonly Words ExportControl = new("switches export", "přepíná export");
    public static readonly Words NothingMore = new("reads only", "jen čte");
    public static readonly Words Described = new("Gleanvolt is told", "Gleanvolt se dozví");

    // The reading.
    public static readonly Words Inverter = new("The inverter", "Střídač");
    public static readonly Words Solar = new("Solar", "Slunce");
    public static readonly Words Grid = new("Grid", "Síť");
    public static readonly Words Battery = new("Battery", "Baterie");
    public static readonly Words Charge = new("State of charge", "Nabití");
    public static readonly Words Read = HostText.Read;
    public static readonly Words NoReadingYet = HostText.NoReadingYet;

    /// <summary>The device line: model, name, and where it is.</summary>
    public static string DescribeDevice(InverterDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var where = string.IsNullOrEmpty(device.Host) ? null : $"{device.Host}:{device.Port}, {Unit.Format(device.UnitId)}";
        return string.Join(", ", new[] { device.Model, device.Name, where }.Where(part => !string.IsNullOrEmpty(part)));
    }

    public static readonly Words Unit = new("unit {0}", "jednotka {0}");
}
