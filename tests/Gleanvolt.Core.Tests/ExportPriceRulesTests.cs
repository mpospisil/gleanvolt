using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests;

public class ExportPriceRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static ExportPrice Slot(DateTimeOffset start, int minutes = 15, decimal price = 1m) =>
        new(start, start.AddMinutes(minutes), price, "CZK");

    private static IReadOnlyList<ExportPriceProblem> Check(IReadOnlyList<ExportPrice> slots, string currency = "CZK") =>
        ExportPriceRules.Check(slots, currency, "CZK", Now);

    private static void AssertOnly(IReadOnlyList<ExportPriceProblem> problems, string key)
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
        AssertOnly(Check([Slot(Now)], "EUR"), "ExportPrice.Currency");

    [Fact]
    public void Refuses_no_slots() => AssertOnly(Check([]), "ExportPrice.Empty");

    [Fact]
    public void Refuses_more_than_2000()
    {
        var slots = Enumerable.Range(0, 2001).Select(i => Slot(Now.AddMinutes(i * 15))).ToList();

        AssertOnly(Check(slots), "ExportPrice.TooMany");
    }

    [Fact]
    public void Refuses_a_slot_not_in_utc()
    {
        var start = new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.FromHours(1));

        AssertOnly(Check([Slot(start)]), "ExportPrice.NotUtc");
    }

    [Fact]
    public void Refuses_a_slot_shorter_than_5_or_longer_than_60_minutes()
    {
        AssertOnly(Check([Slot(Now, 4)]), "ExportPrice.TooShort");
        AssertOnly(Check([Slot(Now, 61)]), "ExportPrice.TooLong");
    }

    [Fact]
    public void Refuses_overlap_and_disorder()
    {
        AssertOnly(Check([Slot(Now), Slot(Now.AddMinutes(10))]), "ExportPrice.Overlap");
        AssertOnly(Check([Slot(Now.AddMinutes(15)), Slot(Now)]), "ExportPrice.Order");
    }

    [Fact]
    public void Refuses_slots_beyond_7_days_either_way()
    {
        AssertOnly(Check([new ExportPrice(Now.AddDays(7), Now.AddDays(7).AddMinutes(15), 1m, "CZK")]), "ExportPrice.TooFarAhead");
        AssertOnly(Check([Slot(Now.AddDays(-7).AddMinutes(-15))]), "ExportPrice.TooFarBack");
    }

    [Fact]
    public void Refuses_an_absurd_price() =>
        AssertOnly(Check([Slot(Now, price: 1_000_001m)]), "ExportPrice.Price");

    [Fact]
    public void Lists_every_problem_at_once()
    {
        var start = new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal(2, Check([Slot(start)], "EUR").Count);
    }
}
