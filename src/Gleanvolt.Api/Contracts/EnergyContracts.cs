using Gleanvolt.Core.Models;
using static Gleanvolt.Api.Contracts.BaseUnits;

namespace Gleanvolt.Api.Contracts;

/// <summary>
/// One window of the site's energy history — by default a quarter hour — recorded whether or not
/// anything was charging.
///
/// <para>Every figure is in watt-hours over the window, and none of them are signed: import and
/// export, charge and discharge, are separate columns rather than one number that changes sign.</para>
/// </summary>
/// <param name="PeriodStart">Start of the window, inclusive.</param>
/// <param name="PeriodEnd">End of the window, exclusive.</param>
/// <param name="LocalDate">The local day this window belongs to, in the site's own zone.</param>
/// <param name="TimeZoneId">The zone that local day was computed in.</param>
/// <param name="SolarWh">What the roof produced.</param>
/// <param name="ForecastSolarWh">What the forecast said it would produce, or null when no forecast covered the window.</param>
/// <param name="GridImportWh">Energy drawn from the grid. Export is not subtracted from it.</param>
/// <param name="GridExportWh">Energy pushed to the grid, as a positive number.</param>
/// <param name="EvWh">Energy delivered to the car, measured at the charger.</param>
/// <param name="BatteryChargeWh">Energy into the home battery.</param>
/// <param name="BatteryDischargeWh">Energy out of the home battery, as a positive number.</param>
/// <param name="HouseLoadWh">Everything the house consumed, the car included — the residual of the energy balance.</param>
/// <param name="OtherLoadsWh">House consumption with the car taken out.</param>
/// <param name="SocStartPercent">Home battery SOC at the start of the window.</param>
/// <param name="SocEndPercent">SOC at the last reading inside it.</param>
/// <param name="SocMinPercent">Lowest SOC observed.</param>
/// <param name="SocMaxPercent">Highest SOC observed.</param>
/// <param name="SocMeanPercent">Time-weighted mean SOC.</param>
/// <param name="Coverage">
/// How much of the window was actually observed, 0 to 1. Read this before trusting a row. Below
/// 1 the service was starting, stopping or had lost the inverter, and every energy figure above is
/// short by the same fraction — a restart at 09:07 is not the sun going out for seven minutes.
/// </param>
/// <param name="SampleCount">How many poll snapshots fed the window. Diagnostic only.</param>
/// <param name="ExportPricePerKwh">
/// What the grid paid per exported kWh over the window, the time-weighted mean of the export price
/// slots, in <paramref name="ExportCurrency"/>; may be negative. Null when the slots do not cover the
/// whole window, or cover it in more than one currency: no price, which is not a price of 0.
/// </param>
/// <param name="ExportEarnings">
/// What the window's export earned: its export in kWh times the price, in <paramref name="ExportCurrency"/>.
/// Negative when the price is; null with the price.
/// </param>
/// <param name="ExportCurrency">ISO 4217 code of the two above; null with them.</param>
public sealed record EnergyIntervalResponse(
    DateTimeOffset PeriodStart,
    DateTimeOffset PeriodEnd,
    DateOnly LocalDate,
    string TimeZoneId,
    double SolarWh,
    double? ForecastSolarWh,
    double GridImportWh,
    double GridExportWh,
    double EvWh,
    double BatteryChargeWh,
    double BatteryDischargeWh,
    double HouseLoadWh,
    double OtherLoadsWh,
    double SocStartPercent,
    double SocEndPercent,
    double SocMinPercent,
    double SocMaxPercent,
    double SocMeanPercent,
    double Coverage,
    int SampleCount,
    decimal? ExportPricePerKwh = null,
    decimal? ExportEarnings = null,
    string? ExportCurrency = null)
{
    internal static EnergyIntervalResponse From(EnergyInterval interval, IReadOnlyList<ExportPrice> exportPrices) =>
        From(interval, EnergyExportPrices.ValueFor(interval, exportPrices));

    private static EnergyIntervalResponse From(EnergyInterval interval, ExportValue? export) => new(
        interval.PeriodStart,
        interval.PeriodEnd,
        interval.LocalDate,
        interval.TimeZoneId,
        Wh(interval.SolarKwh),
        Wh(interval.ForecastSolarKwh),
        Wh(interval.GridImportKwh),
        Wh(interval.GridExportKwh),
        Wh(interval.EvKwh),
        Wh(interval.BatteryChargeKwh),
        Wh(interval.BatteryDischargeKwh),
        Wh(interval.HouseLoadKwh),
        Wh(interval.OtherLoadsKwh),
        interval.SocStartPercent,
        interval.SocEndPercent,
        interval.SocMinPercent,
        interval.SocMaxPercent,
        interval.SocMeanPercent,
        interval.Coverage,
        interval.SampleCount,
        export?.PricePerKwh,
        export?.Earnings,
        export?.Currency);
}

/// <summary>The interval series for a requested range, oldest first.</summary>
/// <param name="From">The start of the range that was queried, inclusive.</param>
/// <param name="To">The end of the range that was queried, exclusive.</param>
/// <param name="Count">How many windows came back.</param>
/// <param name="Intervals">The windows themselves.</param>
public sealed record EnergySeriesResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    int Count,
    IReadOnlyList<EnergyIntervalResponse> Intervals);

/// <summary>
/// A whole local day added up, so "how was Tuesday?" does not mean fetching ninety-six rows and summing
/// them. The same columns as an interval, over a day measured in the site's own zone — so the
/// clocks-change days are the 23 and 25 hours they really are.
/// </summary>
/// <param name="Date">The local day.</param>
/// <param name="TimeZoneId">The zone it was measured in.</param>
/// <param name="From">The instant the day started.</param>
/// <param name="To">The instant it ended.</param>
/// <param name="SolarWh">What the roof produced.</param>
/// <param name="ForecastSolarWh">What the forecast said it would, summed over the windows that had one.</param>
/// <param name="GridImportWh">Energy drawn from the grid.</param>
/// <param name="GridExportWh">Energy pushed to the grid.</param>
/// <param name="EvWh">Energy delivered to the car.</param>
/// <param name="BatteryChargeWh">Energy into the home battery.</param>
/// <param name="BatteryDischargeWh">Energy out of the home battery.</param>
/// <param name="HouseLoadWh">Everything the house consumed, the car included.</param>
/// <param name="OtherLoadsWh">House consumption with the car taken out.</param>
/// <param name="SocStartPercent">Home battery SOC at the first window of the day, or null when the day has no rows.</param>
/// <param name="SocEndPercent">SOC at the last window, or null when the day has no rows.</param>
/// <param name="SocMinPercent">Lowest SOC observed across the day.</param>
/// <param name="SocMaxPercent">Highest SOC observed across the day.</param>
/// <param name="IntervalCount">How many windows were recorded. A complete quarter-hourly day is 96.</param>
/// <param name="Coverage">
/// The mean observed fraction across the day's windows, 0 to 1. Below 1 the totals above are short by
/// roughly that much — the service was not running for all of it.
/// </param>
/// <param name="ExportEarnings">
/// What the day's export earned, summed over the windows that have an export price, in
/// <paramref name="ExportCurrency"/>; may be negative. Null when no window has a price, and when the
/// priced windows are in more than one currency, since a sum across currencies is not a number.
/// </param>
/// <param name="ExportCurrency">ISO 4217 code of <paramref name="ExportEarnings"/>; null with it.</param>
/// <param name="UnpricedExportIntervals">
/// Windows that exported energy but have no price, so <paramref name="ExportEarnings"/> leaves them out.
/// Above 0, the day's earnings are short of what the export was really worth.
/// </param>
public sealed record EnergyDayResponse(
    DateOnly Date,
    string TimeZoneId,
    DateTimeOffset From,
    DateTimeOffset To,
    double SolarWh,
    double? ForecastSolarWh,
    double GridImportWh,
    double GridExportWh,
    double EvWh,
    double BatteryChargeWh,
    double BatteryDischargeWh,
    double HouseLoadWh,
    double OtherLoadsWh,
    double? SocStartPercent,
    double? SocEndPercent,
    double? SocMinPercent,
    double? SocMaxPercent,
    int IntervalCount,
    double Coverage,
    decimal? ExportEarnings = null,
    string? ExportCurrency = null,
    int UnpricedExportIntervals = 0)
{
    internal static EnergyDayResponse Aggregate(
        DateOnly date,
        string timeZoneId,
        DateTimeOffset from,
        DateTimeOffset to,
        IReadOnlyList<EnergyInterval> intervals,
        IReadOnlyList<ExportPrice> exportPrices)
    {
        var ordered = intervals.OrderBy(i => i.PeriodStart).ToList();
        var values = ordered.Select(i => (Interval: i, Value: EnergyExportPrices.ValueFor(i, exportPrices))).ToList();
        var priced = values.Where(v => v.Value is not null).Select(v => v.Value!).ToList();
        var currencies = priced.Select(v => v.Currency).Distinct(StringComparer.Ordinal).ToList();
        var oneCurrency = currencies.Count == 1;

        return new EnergyDayResponse(
            date,
            timeZoneId,
            from,
            to,
            Wh(ordered.Sum(i => i.SolarKwh)),
            // Null rather than zero when nothing forecast the day at all: a summed zero would read as
            // "the forecast expected darkness", which is a different claim from "there was no forecast".
            ordered.Any(i => i.ForecastSolarKwh is not null) ? Wh(ordered.Sum(i => i.ForecastSolarKwh ?? 0)) : null,
            Wh(ordered.Sum(i => i.GridImportKwh)),
            Wh(ordered.Sum(i => i.GridExportKwh)),
            Wh(ordered.Sum(i => i.EvKwh)),
            Wh(ordered.Sum(i => i.BatteryChargeKwh)),
            Wh(ordered.Sum(i => i.BatteryDischargeKwh)),
            Wh(ordered.Sum(i => i.HouseLoadKwh)),
            Wh(ordered.Sum(i => i.OtherLoadsKwh)),
            ordered.Count > 0 ? ordered[0].SocStartPercent : null,
            ordered.Count > 0 ? ordered[^1].SocEndPercent : null,
            ordered.Count > 0 ? ordered.Min(i => i.SocMinPercent) : null,
            ordered.Count > 0 ? ordered.Max(i => i.SocMaxPercent) : null,
            ordered.Count,
            ordered.Count > 0 ? ordered.Average(i => i.Coverage) : 0,
            oneCurrency ? priced.Sum(v => v.Earnings) : null,
            oneCurrency ? currencies[0] : null,
            values.Count(v => v.Value is null && v.Interval.GridExportKwh > 0));
    }
}
