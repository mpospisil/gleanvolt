using Microsoft.Extensions.DependencyInjection;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Components.Pages;
using Gleanvolt.Web.Tests;

namespace Gleanvolt.Web.Screenshots;

/// <summary>
/// The manual's picture of the Grid export page: a sunny June afternoon with a spot export price of 0.12 CZK/kWh,
/// below the owner's minimum of 0.50 CZK/kWh, so price control has switched export off. Export control is
/// enabled and out of dry run; the maximum export power is 7.5 kW, and the inverter's export limit reads 0 kW because
/// export is off.
/// </summary>
public sealed class GridExportScreenshots : ScreenshotTest
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

    /// <summary>14:30 in Prague.</summary>
    private static readonly DateTimeOffset Now = new(2026, 6, 14, 14, 30, 0, TimeSpan.FromHours(2));

    private readonly GridExportStatusHolder _status = new();

    public GridExportScreenshots()
    {
        _status.Set(new GridExportStatus(
            Enabled: true,
            Supported: true,
            DryRun: false,
            PriceFeedConfigured: true,
            Controller: GridExportController.Price,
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
            new FakeGridExportSettings(GridExportController.Price, 0.50m)
            {
                Enabled = true, DryRun = false, MaximumExportWatts = 7_500, MaximumExportWattsLimit = 10_000,
            });
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now, Prague));
        SignedIn();
    }

    [Fact]
    public void The_grid_export_page_under_price_control() =>
        Capture(RenderPage<GridExport>("/grid-export"), "grid-export", selector: "main.content");
}
