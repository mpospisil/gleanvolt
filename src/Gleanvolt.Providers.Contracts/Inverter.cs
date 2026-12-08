namespace Gleanvolt.Providers.Contracts.Inverter;

/// <summary>
/// The inverter kind: a plugin that reads an inverter for Gleanvolt and carries out its battery hold and export
/// commands. Gleanvolt reads it every poll; every decision starts from that reading.
///
/// <para><b>The failsafe rule.</b> Whatever the plugin holds on the inverter (a blocked battery, export off) must end
/// on its own when Gleanvolt goes quiet: when no refresh has come for a while, and when the plugin stops. A hold that
/// the inverter ends by itself (a timed command) needs nothing more than not renewing it.</para>
/// </summary>
public static class InverterContract
{
    /// <summary>The kind's id in the hello.</summary>
    public const string Kind = "inverter";

    /// <summary>The contract's major version: a plugin on another major is refused.</summary>
    public const int Major = 1;

    /// <summary>The contract's minor version.</summary>
    public const int Minor = 0;

    /// <summary>Where the hub is, on Gleanvolt's web port.</summary>
    public const string HubPath = "/providers/inverter";
}

/// <summary>What Gleanvolt can ask of the plugin's inverter.</summary>
/// <param name="HasBatteryHold">It can stop the battery discharging.</param>
/// <param name="HasPhaseOutput">Its readings carry the output per phase.</param>
/// <param name="HasExportControl">It can switch grid export off and back on.</param>
public sealed record InverterFeatures(bool HasBatteryHold, bool HasPhaseOutput, bool HasExportControl);

/// <summary>
/// The inverter as the plugin's own page has it. Reported, never acted on: Gleanvolt shows it (and the REST API's
/// <c>/site</c> forwards it) and never sends any of it back.
/// </summary>
/// <param name="Driver">The family, lower case, such as <c>solax</c> or <c>huawei</c>.</param>
/// <param name="Model">What the box is, or empty.</param>
/// <param name="Name">The owner's name for it, or empty.</param>
/// <param name="Host">Its address, or empty.</param>
/// <param name="Port">Its port, or 0.</param>
/// <param name="UnitId">Its unit id, or 0.</param>
public sealed record InverterDevice(string Driver, string Model, string Name, string Host, int Port, int UnitId);

/// <summary>The inverter part of the hello: what it can do and what it is.</summary>
public sealed record InverterHello(InverterFeatures Features, InverterDevice Device);

/// <summary>Gleanvolt's answer to an inverter plugin's hello.</summary>
public sealed record InverterWelcome : Welcome
{
    /// <summary>Whether Gleanvolt runs in dry run by default. Each command still says its own.</summary>
    public bool DryRun { get; init; }

    /// <summary>Gleanvolt's IANA time zone.</summary>
    public string TimeZone { get; init; } = string.Empty;
}

/// <summary>Power per phase, in W.</summary>
public sealed record PhasePower(double L1, double L2, double L3);

/// <summary>One reading of the inverter.</summary>
/// <param name="ReadAt">When the inverter was read.</param>
/// <param name="PvWatts">Solar power, W, 0 or more.</param>
/// <param name="GridWatts">Grid power, W: positive imports, negative exports.</param>
/// <param name="BatteryWatts">Battery power, W: positive charges, negative discharges.</param>
/// <param name="BatterySocPercent">The battery's state of charge, 0 to 100.</param>
/// <param name="OutputPerPhase">The inverter's output per phase, when it reports one.</param>
/// <param name="HoldsExportOff">Export is off because Gleanvolt switched it off (the plugin's own record).</param>
/// <param name="InReplyTo">The refresh this answers, if any.</param>
public sealed record InverterReading(
    DateTimeOffset ReadAt,
    double PvWatts,
    double GridWatts,
    double BatteryWatts,
    double BatterySocPercent,
    PhasePower? OutputPerPhase = null,
    bool HoldsExportOff = false,
    RequestId? InReplyTo = null);

/// <summary>Hold the battery (stop it discharging) or release it.</summary>
/// <param name="Id">Answered in <see cref="InverterHoldResult.InReplyTo"/>.</param>
/// <param name="Hold">True holds, false releases.</param>
/// <param name="ActivePowerTargetWatts">The active power Gleanvolt computed for the hold; a family that blocks discharge outright ignores it.</param>
/// <param name="DryRun">Write nothing: say what would have been.</param>
/// <param name="Reason">Why, for the plugin's log.</param>
public sealed record InverterHoldCommand(RequestId Id, bool Hold, double ActivePowerTargetWatts, bool DryRun, string Reason);

/// <summary>How a hold command went: the hold's state after it.</summary>
/// <param name="InReplyTo">The command's id.</param>
/// <param name="Error">Why it could not be applied, or null.</param>
public sealed record InverterHoldResult(
    RequestId InReplyTo,
    string? Error,
    bool Held,
    double? ActivePowerTargetWatts,
    DateTimeOffset? ArmedAt,
    bool Wrote);

/// <summary>What an export command asks.</summary>
public enum InverterExportTarget
{
    /// <summary>Change nothing; read the state.</summary>
    Unchanged,

    /// <summary>Export on, at the maximum given.</summary>
    On,

    /// <summary>Export off (limit 0).</summary>
    Off,

    /// <summary>Hand control back: a zero Gleanvolt set goes back up; anything else is left.</summary>
    Release,

    /// <summary>Write the maximum given.</summary>
    Maximum,
}

/// <summary>Switch grid export.</summary>
/// <param name="Id">Answered in <see cref="InverterExportResult.InReplyTo"/>.</param>
/// <param name="MaximumWatts">The maximum export, W, where the target needs one.</param>
/// <param name="DryRun">Write nothing: say what would have been.</param>
/// <param name="Reason">Why, for the plugin's log.</param>
public sealed record InverterExportCommand(RequestId Id, InverterExportTarget Target, int? MaximumWatts, bool DryRun, string Reason);

/// <summary>How an export command went: export's state after it.</summary>
/// <param name="InReplyTo">The command's id.</param>
/// <param name="ExportOn">Whether export is on, when known.</param>
/// <param name="Wrote">Whether anything was written.</param>
/// <param name="InverterAtZero">The limit is 0 and it isn't Gleanvolt's.</param>
/// <param name="Error">Why it could not be applied, or null.</param>
/// <param name="LimitWatts">The limit as Gleanvolt now treats it.</param>
/// <param name="ReadWatts">The limit as read before the command.</param>
/// <param name="RegisterWatts">The limit the inverter really has (differs from <paramref name="LimitWatts"/> in dry run).</param>
/// <param name="HoldsExportOff">Export is off because Gleanvolt switched it off.</param>
public sealed record InverterExportResult(
    RequestId InReplyTo,
    bool? ExportOn,
    bool Wrote,
    bool InverterAtZero,
    string? Error,
    int? LimitWatts = null,
    int? ReadWatts = null,
    int? RegisterWatts = null,
    bool HoldsExportOff = false);

/// <summary>Gleanvolt's inverter hub: what the plugin calls.</summary>
public interface IInverterHub : IProviderHub<InverterWelcome>
{
    /// <summary>A reading, asked for or not.</summary>
    Task<PublishResult> Publish(InverterReading reading);

    /// <summary>The device again, after the owner changed it on the plugin's page.</summary>
    Task Describe(InverterDevice device);

    /// <summary>The answer to <see cref="IInverterClient.SetBatteryHold"/>.</summary>
    Task HoldDone(InverterHoldResult result);

    /// <summary>The answer to <see cref="IInverterClient.SetExport"/>.</summary>
    Task ExportDone(InverterExportResult result);
}

/// <summary>What Gleanvolt calls on the plugin.</summary>
public interface IInverterClient : IProviderClient
{
    /// <summary>Read the inverter now and publish in reply. Sent every poll: it is also Gleanvolt's heartbeat.</summary>
    Task RefreshRequested(RefreshRequest request);

    /// <summary>Hold or release the battery; answer with <see cref="IInverterHub.HoldDone"/>.</summary>
    Task SetBatteryHold(InverterHoldCommand command);

    /// <summary>Switch export; answer with <see cref="IInverterHub.ExportDone"/>.</summary>
    Task SetExport(InverterExportCommand command);
}
