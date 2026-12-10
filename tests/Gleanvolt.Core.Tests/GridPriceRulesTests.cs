using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests;

public class GridPriceRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static GridPrice Slot(DateTimeOffset start, int minutes = 15, decimal price = 1m) =>
        new(start, start.AddMinutes(minutes), "CZK", null, new GridSlotPrice(price, price));

    private static GridPrice Slot(DateTimeOffset start, GridSlotPrice? import, GridSlotPrice? export) =>
        new(start, start.AddMinutes(15), "CZK", import, export);

    private static IReadOnlyList<GridPriceProblem> Check(IReadOnlyList<GridPrice> slots, string currency = "CZK") =>
        GridPriceRules.Check(slots, currency, "CZK", Now);

    private static void AssertOnly(IReadOnlyList<GridPriceProblem> problems, string key)
    {
        var problem = Assert.Single(problems);
        Assert.Equal(key, problem.Phrase.Key);
    }

    [Fact]
    public void Accepts_quarter_hours_with_a_gap_and_a_negative_price()
    {
        var problems = Check([Slot(Now, price: 1.20m), Slot(Now.AddMinutes(15), price: -0.40m), Slot(Now.AddHours(1), price: 0.90m)]);

        Assert.Empty(problems);
    }

    [Fact]
    public void Refuses_another_currency() =>
        AssertOnly(Check([Slot(Now)], "EUR"), "GridPrice.Currency");

    [Fact]
    public void Refuses_no_slots() => AssertOnly(Check([]), "GridPrice.Empty");

    [Fact]
    public void Refuses_more_than_2000()
    {
        var slots = Enumerable.Range(0, 2001).Select(i => Slot(Now.AddMinutes(i * 15))).ToList();

        AssertOnly(Check(slots), "GridPrice.TooMany");
    }

    [Fact]
    public void Refuses_a_slot_not_in_utc()
    {
        var start = new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.FromHours(1));

        AssertOnly(Check([Slot(start)]), "GridPrice.NotUtc");
    }

    [Fact]
    public void Refuses_a_slot_shorter_than_5_or_longer_than_60_minutes()
    {
        AssertOnly(Check([Slot(Now, 4)]), "GridPrice.TooShort");
        AssertOnly(Check([Slot(Now, 61)]), "GridPrice.TooLong");
    }

    [Fact]
    public void Refuses_overlap_and_disorder()
    {
        AssertOnly(Check([Slot(Now), Slot(Now.AddMinutes(10))]), "GridPrice.Overlap");
        AssertOnly(Check([Slot(Now.AddMinutes(15)), Slot(Now)]), "GridPrice.Order");
    }

    [Fact]
    public void Refuses_slots_beyond_7_days_either_way()
    {
        AssertOnly(Check([Slot(Now.AddDays(7))]), "GridPrice.TooFarAhead");
        AssertOnly(Check([Slot(Now.AddDays(-7).AddMinutes(-15))]), "GridPrice.TooFarBack");
    }

    [Fact]
    public void Refuses_an_absurd_price() =>
        AssertOnly(Check([Slot(Now, price: 1_000_001m)]), "GridPrice.Price");

    [Fact]
    public void Lists_every_problem_at_once()
    {
        var start = new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal(2, Check([Slot(start)], "EUR").Count);
    }

    [Fact]
    public void Slot_with_neither_direction_is_refused()
    {
        var problem = Assert.Single(Check([Slot(Now, null, null)]));

        Assert.Equal(0, problem.Slot);
        Assert.Equal("Slot 1 has neither an import nor an export price.", problem.Message);
        Assert.Equal("GridPrice.NoDirection", problem.Phrase.Key);
    }

    [Fact]
    public void Import_only_and_mixed_slots_pass() =>
        Assert.Empty(Check([
            Slot(Now, new GridSlotPrice(2.1m, 2.5m), null),
            Slot(Now.AddMinutes(15), null, new GridSlotPrice(1.8m, 1.5m)),
            Slot(Now.AddMinutes(30), new GridSlotPrice(-0.4m, 0.1m), new GridSlotPrice(-0.4m, -0.7m)),
        ]));

    [Fact]
    public void Absurd_import_spot_is_refused() =>
        AssertOnly(Check([Slot(Now, new GridSlotPrice(1_000_001m, 2m), null)]), "GridPrice.Price");
}
