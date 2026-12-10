using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components.Pages;
using Gleanvolt.Web.Tests;

namespace Gleanvolt.Web.Screenshots;

/// <summary>
/// The manual's picture of the Grid export page: a sunny June afternoon with a spot export price of 0.12 CZK/kWh,
/// below the owner's minimum of 0.50 CZK/kWh, so export control has switched export off. Export control is
/// enabled and out of dry run; the maximum export power is 7.5 kW, and the inverter's export limit reads 0 kW because
/// export is off. Above it the export prices: today's (falling below zero around 13:00) and tomorrow's, with the
/// minimum dashed across both, from a paired price plugin whose own page is collapsed.
/// </summary>
public sealed class GridExportScreenshots : ScreenshotTest
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    /// <summary>14:30 in Prague.</summary>
    private static readonly DateTimeOffset Now = new(2026, 6, 14, 14, 30, 0, TimeSpan.FromHours(2));

    private readonly GridExportStatusHolder _status = new();
    private readonly FakeGridPriceStore _prices = new();
    private readonly FakeExternalProviders _providers = new();

    public GridExportScreenshots()
    {
        _status.Set(new GridExportStatus(
            Enabled: true,
            Supported: true,
            DryRun: false,
            PriceFeedConfigured: true,
            ExportOn: false,
            Reason: GridExportReason.PriceBelowMinimum,
            PricePerKwh: 0.12m,
            MinimumPricePerKwh: 0.50m,
            Currency: "CZK",
            Since: new DateTimeOffset(2026, 6, 14, 13, 15, 0, TimeSpan.FromHours(2)),
            LastWriteError: null,
            Timestamp: Now,
            MaximumExportWatts: 7_500,
            InverterLimitWatts: 0));

        Services.AddSingleton(_status);
        Services.AddSingleton<IGridExportSettings>(
            new FakeGridExportSettings(0.50m)
            {
                Enabled = true, DryRun = false, MaximumExportWatts = 7_500, MaximumExportWattsLimit = 10_000,
            });
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now, Prague));

        _providers.Set(new ExternalProviderStatus(
            "grid-price", "Grid prices", "/providers/grid-price", HasToken: true, ExternalProviderState.Connected,
            ProviderId: "spotovky", ProviderName: "Spotovky", ProviderVersion: "1.0.0", Since: Now.AddHours(-5),
            LastDataAt: Now.AddMinutes(-20), Healthy: true, PageUrl: new Uri("http://127.0.0.1:8110/"),
            RememberedProviderId: "spotovky"));
        Services.AddSingleton<IExternalProviders>(_providers);
        AddPrices();
        Services.AddSingleton<IGridPriceTimelineSource>(new FakeGridPriceTimelineSource(_prices));
        Services.AddSingleton<ITariffEditor>(new FakeTariffEditor());
        SignedIn();
    }

    // Two June days of hourly spot-based prices in CZK/kWh: dear morning and evening, falling through the sunny
    // middle of the day -- today a little below zero around 13:00 -- tomorrow a cloudier, flatter day.
    private void AddPrices()
    {
        var midnight = new DateTimeOffset(2026, 6, 14, 0, 0, 0, TimeSpan.FromHours(2));
        foreach (var (day, depth) in new[] { (0, 3.0), (1, 1.6) })
        {
            for (var hour = 0; hour < 24; hour++)
            {
                var start = midnight.AddDays(day).AddHours(hour);
                var price = 2.2 + 0.9 * Math.Sin((hour - 3) / 24.0 * 2 * Math.PI) - depth * Math.Exp(-Math.Pow((hour - 13) / 2.5, 2));
                if (day == 0 && hour == 14)
                {
                    price = 0.12; // the price now, as the status line above says
                }

                _prices.Slots.Add(new ExportPrice(start, start.AddHours(1), (decimal)Math.Round(price, 2), "CZK"));
            }
        }
    }

    [Fact]
    public void The_grid_export_page_with_export_control_on() =>
        Capture(RenderPage<GridExport>("/grid-export"), "grid-export", selector: "main.content");
}
