using Gleanvolt.Providers.Contracts.GridPrice;
using Gleanvolt.Providers.Testing;

namespace Gleanvolt.Providers.Tests;

/// <summary>The package's copy of the grid price rules: what a plugin's own tests check against.</summary>
public sealed class GridPriceDataRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    private static GridPriceSlot Slot(int quarter, GridSlotPrice? import, GridSlotPrice? export) =>
        new(Now.AddMinutes(quarter * 15), Now.AddMinutes(quarter * 15 + 15), import, export);

    private static IReadOnlyList<string> Check(params GridPriceSlot[] slots) =>
        GridPriceDataRules.Check(new GridPriceData(Now, null, "CZK", slots), "CZK", Now);

    [Fact]
    public void Import_only_slot_passes() =>
        Assert.Empty(Check(Slot(0, new GridSlotPrice(2.1m, 2.5m), null)));

    [Fact]
    public void Mixed_slots_pass() =>
        Assert.Empty(Check(
            Slot(0, new GridSlotPrice(2.1m, 2.5m), null),
            Slot(1, null, new GridSlotPrice(1.8m, 1.5m)),
            Slot(2, new GridSlotPrice(-0.4m, 0.1m), new GridSlotPrice(-0.4m, -0.7m))));

    [Fact]
    public void Slot_with_neither_direction_is_refused() =>
        Assert.Equal(["Slot 1 has neither an import nor an export price."], Check(Slot(0, null, null)));

    [Fact]
    public void Absurd_import_spot_is_refused() =>
        Assert.Equal(["Slot 1 has a price that cannot be right."], Check(Slot(0, new GridSlotPrice(1_000_001m, 2m), null)));
}
