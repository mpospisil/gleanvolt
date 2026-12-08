using System.Globalization;
using System.Text.RegularExpressions;
using Gleanvolt.Core.Models;
using Gleanvolt.Devices;
using static System.FormattableString;

namespace Gleanvolt.Core.Configuration;

/// <summary>
/// What makes a described PV system a usable one: every rule the <c>Pv</c> section is held to, stated
/// once (issue #111).
///
/// <para><b>Why this is in Core and not in the host.</b> Two things validate an installation and they
/// are not in the same process. The controller validates at startup, where a bad site is a startup
/// failure. The portal validates at save time, where a bad site is a form that will not submit — and
/// it has to, because a configuration accepted in a browser and refused at the next poll takes a house
/// down with the error visible only in a log file in somebody's garage. Two hand-maintained copies of
/// "tilt is 0..90" is one copy too many, and the copy that drifts is the one nobody is running tests
/// against.</para>
///
/// <para><b>Rules here, composition in the host.</b> This type validates and normalises; it does not
/// decide what a Modbus client is registered under. That is why the inverter device id is
/// a parameter rather than a constant read from <c>Gleanvolt.Infrastructure</c> — Core depends on
/// nothing, and it is the dependency-free-ness that lets a cloud portal link it without dragging
/// Modbus, MQTT and a Blazor UI into a container that will never speak to a device.</para>
///
/// <para><b>Every problem, not the first.</b> Problems are collected into the caller's list rather than
/// thrown, so that a caller reporting several sections at once reports them together. Fixing
/// configuration one restart per mistake is a miserable way to spend an evening.</para>
/// </summary>
public static partial class PvSystemRules
{
    /// <summary>The inverter driver an empty <c>Pv:Inverter:Driver</c> means (issue #318).</summary>
    public const string DefaultInverterDriver = "solax";

    // What a caller that names no drivers is held to: the default, with DeviceConfig's defaults and SolaX's
    // capabilities. A host passes the drivers it has registered instead; this is for the portal, and for
    // the rules on their own.
    private static readonly IReadOnlyList<InverterDriverInfo> DefaultInverterDrivers =
    [
        new(
            DefaultInverterDriver,
            "SolaX",
            new ModbusDefaults(Port: 502, UnitId: 1, MinRequestInterval: TimeSpan.FromMilliseconds(250)),
            new InverterCapabilities(HasBatteryHold: true, HasPhaseOutput: true, HasExportControl: true)),
    ];

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,47}$")]
    private static partial Regex Slug();

    /// <summary>
    /// Validates a described system and normalises it into the shape everything downstream reads.
    /// </summary>
    /// <param name="pv">The section as bound. Never null; an empty instance is a describable state.</param>
    /// <param name="inverterDeviceId">
    /// The id to give the resolved inverter — the key its Modbus client is registered under in a host
    /// that has one. A caller that only wants the rules can pass anything; see <see cref="Validate"/>.
    /// </param>
    /// <param name="problems">
    /// Collects every problem found, each naming the configuration key it is about. The caller decides
    /// what a non-empty list means: a startup failure in the controller, a rejected save in the portal.
    /// </param>
    /// <param name="inverterDrivers">
    /// The inverter drivers the caller can run, which <c>Pv:Inverter:Driver</c> must name one of. Their
    /// defaults fill in an inverter address the configuration left incomplete. Null means only
    /// <see cref="DefaultInverterDriver"/>.
    /// </param>
    /// <returns>
    /// The resolved system. When <paramref name="problems"/> is non-empty this is a partially-filled
    /// placeholder — it exists so that resolution can continue and report everything, not to be used.
    /// </returns>
    public static PvSystemInfo Resolve(
        PvSystemOptions pv,
        string inverterDeviceId,
        ConfigurationProblems problems,
        IReadOnlyList<InverterDriverInfo>? inverterDrivers = null,
        bool inverterFromPlugin = false)
    {
        ArgumentNullException.ThrowIfNull(pv);
        ArgumentNullException.ThrowIfNull(problems);

        // Behind a plugin, the inverter's address, driver and topology are on the plugin's own page: none is asked
        // for here, and a leftover Pv:Inverter section is not read.
        var driver = inverterFromPlugin ? null : ResolveInverterDriver(pv, inverterDrivers ?? DefaultInverterDrivers, problems);
        var unmeteredGridPhase = ResolveUnmeteredGridPhase(pv, problems);

        // The blind-phase estimate is built from the inverter's own output per phase; a family that does not
        // report it cannot be corrected, and running uncorrected while the owner believes otherwise is the
        // failure the setting exists to end.
        if (unmeteredGridPhase is not null && driver is { Capabilities.HasPhaseOutput: false })
        {
            problems.Add(
                $"Pv:Inverter:UnmeteredGridPhase cannot be used with the {driver.DisplayName} driver: it does not "
                + "report the inverter's output per phase, which the estimate needs. Leave it empty.",
                Phrase.Of("Config.PvPhaseNotSupported", new PhraseArg.Text(driver.DisplayName)));
        }

        var topology = inverterFromPlugin ? string.Empty : ResolveTopology(pv, driver, problems);
        var id = ResolveId(pv, problems);
        var (latitude, longitude) = ResolveLocation(pv, problems);

        return new PvSystemInfo(
            Id: id,
            Name: string.IsNullOrWhiteSpace(pv.Name) ? id : pv.Name.Trim(),
            Address: pv.Address.Trim(),
            Latitude: latitude,
            Longitude: longitude,
            AzimuthDegrees: Normalise(Range(pv.AzimuthDegrees, -360, 360, "Pv:AzimuthDegrees", problems)),
            TiltDegrees: Range(pv.TiltDegrees, 0, 90, "Pv:TiltDegrees", problems),
            // The keys are in kWp and kW, as installers state them; the model holds watts (#263).
            PeakPowerWatts: Positive(pv.CapacityKwp, "Pv:CapacityKwp", problems) * 1000,
            InverterCapacityWatts: Positive(pv.InverterCapacityKw, "Pv:InverterCapacityKw", problems) * 1000,
            LossFactor: Fraction(pv.LossFactor, "Pv:LossFactor", problems),
            InstallDate: ParseInstallDate(pv.InstallDate, problems),
            Inverter: inverterFromPlugin
                ? new PvDeviceInfo(inverterDeviceId, string.Empty, string.Empty, new DeviceConfig { Host = string.Empty })
                : ResolveInverter(pv, inverterDeviceId, driver?.Defaults, problems))
        {
            UnmeteredGridPhase = unmeteredGridPhase,
            InverterDriver = inverterFromPlugin ? string.Empty : driver?.Id ?? NormaliseDriverId(pv),
            InverterTopology = topology,
        };
    }

    // Empty is the driver's first way; anything else must be one the driver lists. A driver reached one way
    // only takes nothing here: a value would claim a gateway the driver never reads through.
    private static string ResolveTopology(PvSystemOptions pv, InverterDriverInfo? driver, ConfigurationProblems problems)
    {
        var value = pv.Inverter?.Topology.Trim().ToLowerInvariant() ?? string.Empty;
        if (driver is null)
        {
            return value;
        }

        if (driver.Topologies.Count == 0)
        {
            if (value.Length > 0)
            {
                problems.Add(
                    $"Pv:Inverter:Topology ('{value}') cannot be used with the {driver.DisplayName} driver: it is reached "
                    + "one way only. Leave it empty.",
                    Phrase.Of("Config.PvTopologyNone", new PhraseArg.Text(value), new PhraseArg.Text(driver.DisplayName)));
            }

            return string.Empty;
        }

        if (value.Length == 0)
        {
            return driver.Topologies[0].Id;
        }

        if (driver.Topologies.All(topology => topology.Id != value))
        {
            var known = string.Join(", ", driver.Topologies.Select(topology => topology.Id));
            problems.Add(
                $"Pv:Inverter:Topology ('{value}') is not a way the {driver.DisplayName} driver reaches an inverter: "
                + $"{known}. Empty means {driver.Topologies[0].Id}.",
                Phrase.Of("Config.PvTopology", new PhraseArg.Text(value), new PhraseArg.Text(driver.DisplayName),
                    new PhraseArg.Text(known), new PhraseArg.Text(driver.Topologies[0].Id)));
        }

        return value;
    }

    // Empty is the default, so nothing configured before the field existed has to change. Anything else
    // must be a driver this host has: an inverter spoken to in another family's dialect reads nonsense,
    // and a fallback to SolaX would hide the typo behind exactly that.
    private static InverterDriverInfo? ResolveInverterDriver(
        PvSystemOptions pv, IReadOnlyList<InverterDriverInfo> drivers, ConfigurationProblems problems)
    {
        var id = NormaliseDriverId(pv);
        var driver = drivers.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));

        if (driver is null)
        {
            var known = string.Join(", ", drivers.Select(candidate => candidate.Id));
            problems.Add(
                $"Pv:Inverter:Driver ('{id}') is not an inverter driver this Gleanvolt knows. Known drivers: {known}. "
                + $"Empty means {DefaultInverterDriver}.",
                Phrase.Of("Config.PvDriver", new PhraseArg.Text(id), new PhraseArg.Text(known), new PhraseArg.Text(DefaultInverterDriver)));
        }

        return driver;
    }

    /// <summary>
    /// The charge-control limits against what the charger can do (issues #349, #440): a minimum below its
    /// lowest setpoint, a maximum above its highest, or more phases than it supplies would have the controller
    /// command something the charger cannot honour. Checked when a charger plugin says hello.
    /// </summary>
    /// <param name="charger">The charger's name, for the message.</param>
    /// <param name="capabilities">What the charger can do.</param>
    /// <param name="minAmps"><c>ChargeControl:MinChargingCurrentAmps</c>.</param>
    /// <param name="maxAmps"><c>ChargeControl:MaxChargingCurrentAmps</c>.</param>
    /// <param name="phases"><c>ChargeControl:Phases</c>.</param>
    /// <param name="problems">Where a refusal goes.</param>
    public static void CheckChargeLimits(
        string charger, EvChargerCapabilities capabilities, int minAmps, int maxAmps, int phases, ConfigurationProblems problems)
    {
        ArgumentNullException.ThrowIfNull(charger);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(problems);

        if (minAmps < capabilities.MinCurrentAmps)
        {
            problems.Add(
                $"ChargeControl:MinChargingCurrentAmps ({minAmps} A) is below the lowest current the {charger} "
                + $"charger charges at ({capabilities.MinCurrentAmps} A).",
                Phrase.Of("Config.ChargerMinAmps", new PhraseArg.Number(minAmps), new PhraseArg.Text(charger),
                    new PhraseArg.Number(capabilities.MinCurrentAmps)));
        }

        if (maxAmps > capabilities.MaxCurrentAmps)
        {
            problems.Add(
                $"ChargeControl:MaxChargingCurrentAmps ({maxAmps} A) is above the highest current the {charger} "
                + $"charger accepts ({capabilities.MaxCurrentAmps} A).",
                Phrase.Of("Config.ChargerMaxAmps", new PhraseArg.Number(maxAmps), new PhraseArg.Text(charger),
                    new PhraseArg.Number(capabilities.MaxCurrentAmps)));
        }

        if (phases > capabilities.Phases)
        {
            problems.Add(
                $"ChargeControl:Phases ({phases}) is more than the {charger} charger supplies ({capabilities.Phases}).",
                Phrase.Of("Config.ChargerPhases", new PhraseArg.Number(phases), new PhraseArg.Text(charger),
                    new PhraseArg.Number(capabilities.Phases)));
        }
    }

    private static string NormaliseDriverId(PvSystemOptions pv)
    {
        var id = pv.Inverter?.Driver.Trim().ToLowerInvariant() ?? string.Empty;
        return id.Length == 0 ? DefaultInverterDriver : id;
    }

    // Empty is the ordinary installation. Both spellings are accepted because the one on the inverter's
    // display and in its register names is SolaX's R/S/T, and the one on an electrician's drawing is L1-L3.
    private static Gleanvolt.Devices.GridPhase? ResolveUnmeteredGridPhase(PvSystemOptions pv, ConfigurationProblems problems)
    {
        var value = pv.Inverter?.UnmeteredGridPhase.Trim() ?? string.Empty;

        Gleanvolt.Devices.GridPhase? phase = value.ToUpperInvariant() switch
        {
            "L1" or "R" => Gleanvolt.Devices.GridPhase.L1,
            "L2" or "S" => Gleanvolt.Devices.GridPhase.L2,
            "L3" or "T" => Gleanvolt.Devices.GridPhase.L3,
            _ => null,
        };

        if (phase is null && value.Length > 0)
        {
            problems.Add(
                $"Pv:Inverter:UnmeteredGridPhase ('{value}') must be L1, L2 or L3 (or SolaX's R, S or T), or "
                + "empty for a grid meter that measures all three phases.", Phrase.Of("Config.PvPhase", new PhraseArg.Text(value)));
        }

        return phase;
    }

    /// <summary>
    /// The rules on their own, for a caller that wants to know whether a system is describable rather
    /// than what it resolves to — the portal validating a form before it writes a row.
    /// </summary>
    /// <returns>Every problem found, each naming the configuration key it is about. Empty means usable.</returns>
    /// <param name="pv">The section as bound.</param>
    /// <param name="inverterDrivers">See <see cref="Resolve"/>.</param>
    public static ConfigurationProblems Validate(PvSystemOptions pv, IReadOnlyList<InverterDriverInfo>? inverterDrivers = null)
    {
        var problems = new ConfigurationProblems();
        Resolve(pv, DefaultInverterDeviceId, problems, inverterDrivers);
        return problems;
    }

    // Only ever handed to the throwaway Resolve in Validate, whose PvSystemInfo is discarded. The host
    // passes its own; this exists so Validate does not ask its caller for an id it will not look at.
    private const string DefaultInverterDeviceId = "Inverter";

    // Optional, still. Nothing consumes the id yet -- it becomes the MQTT topic segment and the Home
    // Assistant device identity in the phase that publishes them, and that is the phase in which an
    // anonymous system stops being a describable one.
    private static string ResolveId(PvSystemOptions pv, ConfigurationProblems problems)
    {
        var id = pv.Id.Trim();

        if (id.Length == 0)
        {
            return string.Empty;
        }

        if (!Slug().IsMatch(id))
        {
            problems.Add(
                $"Pv:Id ('{id}') must be a slug: lower-case letters, digits, '-' and '_', starting with a "
                + "letter or digit, at most 48 characters. It becomes an MQTT topic segment and a Home "
                + "Assistant object id.", Phrase.Of("Config.PvIdSlug", new PhraseArg.Text(id)));
        }

        return id;
    }

    // Half a location describes nowhere, so it is read as none -- not refused: nothing the controller
    // needs to run depends on where the site is, only the weather does, and that is off without one.
    // Setup lists it as a recommended setting (SetupStatusEvaluator), so it is not silently lost.
    private static (double? Latitude, double? Longitude) ResolveLocation(PvSystemOptions pv, ConfigurationProblems problems)
    {
        if (pv.Latitude is null != pv.Longitude is null)
        {
            return (null, null);
        }

        Range(pv.Latitude, -90, 90, "Pv:Latitude", problems);
        Range(pv.Longitude, -180, 180, "Pv:Longitude", problems);

        return (pv.Latitude, pv.Longitude);
    }

    private static PvDeviceInfo ResolveInverter(
        PvSystemOptions pv, string inverterDeviceId, ModbusDefaults? defaults, ConfigurationProblems problems)
    {
        var name = pv.Inverter?.Name.Trim() ?? string.Empty;
        var model = pv.Inverter?.Model.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(pv.Inverter?.Host))
        {
            problems.Add("No inverter is configured. Set Pv:Inverter:Host.", Phrase.Of("Config.PvNoInverter"));

            // A placeholder so the rest of the resolution can be reported too; the throw the caller makes
            // is unconditional once anything has landed in `problems`.
            return new PvDeviceInfo(inverterDeviceId, name, model, new DeviceConfig { Host = string.Empty });
        }

        ValidateConnection(pv.Inverter, "Pv:Inverter", problems);

        return new PvDeviceInfo(inverterDeviceId, name, model, pv.Inverter.ToDeviceConfig(defaults));
    }

    private static void ValidateConnection(PvDeviceOptions device, string path, ConfigurationProblems problems)
    {
        if (device.Port is { } port && port is < 1 or > 65535)
        {
            problems.Add($"{path}:Port ({port}) is not a TCP port.", Phrase.Of("Config.PvPort", new PhraseArg.Text(path), new PhraseArg.Number(port)));
        }

        if (device.MinRequestInterval is { } interval && interval < TimeSpan.Zero)
        {
            problems.Add($"{path}:MinRequestInterval ({interval}) cannot be negative.", Phrase.Of("Config.PvInterval", new PhraseArg.Text(path), new PhraseArg.Duration(interval)));
        }
    }

    private static DateOnly? ParseInstallDate(string value, ConfigurationProblems problems)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        problems.Add($"Pv:InstallDate ('{value}') is not a date. Write it as yyyy-MM-dd.", Phrase.Of("Config.PvInstallDate", new PhraseArg.Text(value)));
        return null;
    }

    private static double? Range(double? value, double min, double max, string key, ConfigurationProblems problems)
    {
        if (value is { } number && (number < min || number > max))
        {
            problems.Add($"{key} ({number}) is outside {min}..{max}.", Phrase.Of("Config.Range", new PhraseArg.Text(key), new PhraseArg.Text(Invariant($"{number}")), new PhraseArg.Text(Invariant($"{min}")), new PhraseArg.Text(Invariant($"{max}"))));
        }

        return value;
    }

    private static double? Positive(double? value, string key, ConfigurationProblems problems)
    {
        if (value is { } number && number <= 0)
        {
            problems.Add($"{key} ({number}) must be greater than zero.", Phrase.Of("Config.Positive", new PhraseArg.Text(key), new PhraseArg.Text(Invariant($"{number}"))));
        }

        return value;
    }

    private static double? Fraction(double? value, string key, ConfigurationProblems problems)
    {
        if (value is { } number && (number <= 0 || number > 1))
        {
            problems.Add($"{key} ({number}) must be a fraction in (0, 1].", Phrase.Of("Config.Fraction", new PhraseArg.Text(key), new PhraseArg.Text(Invariant($"{number}"))));
        }

        return value;
    }

    // -90 and 270 are the same direction, and both are things people write -- Solcast's own rooftop-site
    // definition uses the negative half, so a value copied from there arrives as -180 for due south.
    // Storing one of them means anything reading the site back gets a bearing it can compare without
    // normalising first.
    private static double? Normalise(double? azimuth) => azimuth is { } degrees ? (degrees % 360 + 360) % 360 : null;
}
