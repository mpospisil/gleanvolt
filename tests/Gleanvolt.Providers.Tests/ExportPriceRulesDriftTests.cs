using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Gleanvolt.Providers.Testing;

namespace Gleanvolt.Providers.Tests;

/// <summary>The English-only copy of the rules in Gleanvolt.Providers.Testing says what Gleanvolt's own says.</summary>
public sealed class ExportPriceRulesDriftTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static ExportPriceSlot Slot(DateTimeOffset start, int minutes = 15, decimal price = 1m) =>
        new(start, start.AddMinutes(minutes), price);

    public static TheoryData<string, string, ExportPriceSlot[]> Cases => new()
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
        { "too many", "CZK", Enumerable.Range(0, 2001).Select(i => Slot(Now.AddMinutes(i * 15))).ToArray() },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Testing_rules_agree_with_Gleanvolts(string name, string currency, ExportPriceSlot[] slots)
    {
        var ours = ExportPriceDataRules.Check(new ExportPriceData(Now, null, currency, slots), "CZK", Now);
        var theirs = ExportPriceRules.Check(
            slots.Select(s => new ExportPrice(s.Start, s.End, s.PricePerKwh, currency)).ToList(), currency, "CZK", Now)
            .Select(problem => problem.Message).ToList();

        Assert.True(theirs.SequenceEqual(ours), $"{name}: Gleanvolt says [{string.Join(" | ", theirs)}], the package says [{string.Join(" | ", ours)}].");
    }
}
