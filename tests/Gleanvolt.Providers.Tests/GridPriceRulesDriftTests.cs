using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;
using GridSlotPrice = Gleanvolt.Providers.Contracts.GridPrice.GridSlotPrice;
using Gleanvolt.Providers.Contracts.GridPrice;
using Gleanvolt.Providers.Testing;

namespace Gleanvolt.Providers.Tests;

/// <summary>The English-only copy of the rules in Gleanvolt.Providers.Testing says what Gleanvolt's own says.</summary>
public sealed class GridPriceRulesDriftTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static GridPriceSlot Slot(DateTimeOffset start, int minutes = 15, decimal price = 1m) =>
        new(start, start.AddMinutes(minutes), null, new GridSlotPrice(price, price));

    private static GridPriceSlot ImportSlot(DateTimeOffset start, decimal price) =>
        new(start, start.AddMinutes(15), new GridSlotPrice(price, price), null);

    private static GridPriceSlot BothSlot(DateTimeOffset start) =>
        new(start, start.AddMinutes(15), new GridSlotPrice(2m, 2.4m), new GridSlotPrice(2m, 1.7m));

    private static Gleanvolt.Core.Models.GridSlotPrice? Core(GridSlotPrice? price) =>
        price is null ? null : new(price.SpotPerKwh, price.FinalPerKwh);

    public static TheoryData<string, string, GridPriceSlot[]> Cases => new()
    {
        { "valid", "CZK", [Slot(Now, price: 1.2m), Slot(Now.AddMinutes(15), price: -0.4m), Slot(Now.AddHours(1))] },
        { "wrong currency", "EUR", [Slot(Now)] },
        { "empty", "CZK", [] },
        { "not UTC", "CZK", [Slot(new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.FromHours(1)))] },
        { "too short", "CZK", [Slot(Now, 4)] },
        { "too long", "CZK", [Slot(Now, 61)] },
        { "overlap", "CZK", [Slot(Now), Slot(Now.AddMinutes(10))] },
        { "out of order", "CZK", [Slot(Now.AddHours(1)), Slot(Now)] },
        { "too far ahead", "CZK", [Slot(Now.AddDays(7))] },
        { "too far back", "CZK", [Slot(Now.AddDays(-8))] },
        { "absurd price", "CZK", [Slot(Now, price: 1_000_001m)] },
        { "import only", "CZK", [ImportSlot(Now, 2.1m)] },
        { "mixed", "CZK", [ImportSlot(Now, 2.1m), Slot(Now.AddMinutes(15)), BothSlot(Now.AddMinutes(30))] },
        { "no direction", "CZK", [new GridPriceSlot(Now, Now.AddMinutes(15), null, null)] },
        { "absurd import", "CZK", [ImportSlot(Now, 1_000_001m)] },
        { "too many", "CZK", Enumerable.Range(0, 2001).Select(i => Slot(Now.AddMinutes(i * 15))).ToArray() },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Testing_rules_agree_with_Gleanvolts(string name, string currency, GridPriceSlot[] slots)
    {
        var ours = GridPriceDataRules.Check(new GridPriceData(Now, null, currency, slots), "CZK", Now);
        var theirs = GridPriceRules.Check(
            slots.Select(s => new GridPrice(s.Start, s.End, currency, Core(s.Import), Core(s.Export))).ToList(), currency, "CZK", Now)
            .Select(problem => problem.Message).ToList();

        Assert.True(theirs.SequenceEqual(ours), $"{name}: Gleanvolt says [{string.Join(" | ", theirs)}], the package says [{string.Join(" | ", ours)}].");
    }
}
