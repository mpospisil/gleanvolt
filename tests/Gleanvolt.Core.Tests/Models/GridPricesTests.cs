using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Models;

/// <summary>What the export consumers see of the grid prices: the export final price, and only where there is one.</summary>
public class GridPricesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ExportFinal_skips_import_only_slots_and_uses_final()
    {
        IReadOnlyList<GridPrice> slots =
        [
            new(T0, T0.AddMinutes(15), "CZK", new GridSlotPrice(2m, 2.4m), null),
            new(T0.AddMinutes(15), T0.AddMinutes(30), "CZK", null, new GridSlotPrice(-1m, -1.3m)),
            new(T0.AddMinutes(30), T0.AddMinutes(45), "CZK", new GridSlotPrice(2m, 2.4m), new GridSlotPrice(null, 2m)),
        ];

        Assert.Equal(
            [
                new ExportPrice(T0.AddMinutes(15), T0.AddMinutes(30), -1.3m, "CZK"),
                new ExportPrice(T0.AddMinutes(30), T0.AddMinutes(45), 2m, "CZK"),
            ],
            slots.ExportFinal());
    }
}
