using System.Text.Json;
using System.Text.Json.Serialization;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Hosting.Resume;

/// <summary>
/// The runtime numbers that tune the charge modes, as somebody last set them (#421). Each is null until
/// it is changed from the web UI, MQTT or the API, and a null value keeps following its configuration:
/// only a value somebody chose outlives a restart, and a config edit still reaches every value nobody
/// touched.
/// </summary>
public sealed record SavedChargeSettings
{
    /// <summary>Forecasted's minimum battery SOC, in percent.</summary>
    public double? MinBatterySocFloorPercent { get; init; }

    /// <summary>Forecasted's SOC resume margin above that floor, in percent.</summary>
    public double? FloorResumeMarginPercent { get; init; }

    /// <summary>SolarGrid's minimum solar surplus, in watts.</summary>
    public double? MinSolarSurplusWatts { get; init; }

    /// <summary>
    /// Low tariff only for FastNoBattery, as an earlier build kept it. Read when no <see cref="FastNoBatteryPriceLimit"/>
    /// is saved, and still written (true while the limit is on) so an older build keeps waiting through high tariff.
    /// </summary>
    public bool? FastNoBatteryLowTariffOnly { get; init; }

    /// <summary>Low tariff only for SolarGrid, kept the same way.</summary>
    public bool? SolarGridLowTariffOnly { get; init; }

    /// <summary>The one price limit value every mode compares with, per kWh; null while none is set.</summary>
    public decimal? PriceLimitPerKwh { get; init; }

    /// <summary>FastNoBattery's price limit: its on/off, and the one value again for an older build.</summary>
    public ChargePriceLimit? FastNoBatteryPriceLimit { get; init; }

    /// <summary>SolarGrid's price limit, kept the same way.</summary>
    public ChargePriceLimit? SolarGridPriceLimit { get; init; }

    // An earlier build also kept gridExportController and gridExportApiCommand here: who controlled grid export
    // and an API client's last command. Both are gone (export control on is price control); a file that still
    // holds them loads, the two are ignored, and the next write leaves them out.

    /// <summary>The lowest export price, per kWh, at which export is on while export control is on.</summary>
    public decimal? GridExportMinimumPricePerKwh { get; init; }

    /// <summary>Which export price the minimum is compared with; null is final.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<PriceBasis>))]
    public PriceBasis? GridExportPriceBasis { get; init; }

    /// <summary>Whether grid export control is on, as somebody last switched it.</summary>
    public bool? GridExportEnabled { get; init; }

    /// <summary>Whether grid export control is a dry run, as somebody last switched it.</summary>
    public bool? GridExportDryRun { get; init; }

    /// <summary>The maximum export power, in watts (the inverter's export limit); null until saved or read.</summary>
    public int? GridExportMaximumWatts { get; init; }

    /// <summary>Whether a saved maximum export power is still to be written to the inverter.</summary>
    public bool? GridExportMaximumPending { get; init; }
}

/// <summary>
/// Keeps <see cref="SavedChargeSettings"/> on disk beside the mode (<see cref="ChargeModeFile"/>), so a
/// resumed mode runs with the numbers it ran with before (#421). Separate from the mode's file because
/// the settings are independent of it: they hold with no mode running, and a mode that is not resumed
/// keeps them all the same. Written on every change, which happens only when somebody changes one.
///
/// <para>A file that cannot be read is logged and treated as nothing saved: every value comes from
/// configuration. A failed write is logged and the new value applies until the next restart.</para>
/// </summary>
public sealed class ChargeSettingsFile
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ILogger<ChargeSettingsFile> _logger;
    private readonly Lock _gate = new();
    private SavedChargeSettings _current;

    /// <param name="path">The absolute path of the file, whether or not it exists yet.</param>
    /// <param name="logger">Where reads and failed writes are recorded.</param>
    public ChargeSettingsFile(string path, ILogger<ChargeSettingsFile> logger)
    {
        Path = path;
        _logger = logger;
        Saved = Load();
        _current = Saved;
    }

    /// <summary>Where the settings are kept.</summary>
    public string Path { get; }

    /// <summary>What the file held when the service started; all null when it held nothing usable.</summary>
    public SavedChargeSettings Saved { get; }

    /// <summary>Applies <paramref name="change"/> to what is kept and writes the result.</summary>
    public void Update(Func<SavedChargeSettings, SavedChargeSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            var next = change(_current);
            if (next == _current)
            {
                return;
            }

            _current = next;
            Write(next);
        }
    }

    private SavedChargeSettings Load()
    {
        if (!File.Exists(Path))
        {
            return new SavedChargeSettings();
        }

        try
        {
            if (JsonSerializer.Deserialize<SavedChargeSettings>(File.ReadAllText(Path), Json) is { } saved)
            {
                return saved;
            }

            _logger.LogWarning("{Path} holds no settings, so the configured values apply.", Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException)
        {
            _logger.LogWarning("{Path} could not be read ({Reason}), so the configured values apply.", Path, ex.Message);
        }

        return new SavedChargeSettings();
    }

    // Atomically, as ChargeModeFile writes: a temporary file beside it, then a rename.
    private void Write(SavedChargeSettings value)
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = Path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
            File.Move(temporary, Path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(
                "Could not write {Path} ({Reason}); the change applies, but a restart goes back to the earlier value.",
                Path,
                ex.Message);
        }
    }
}
