using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Configuration;

/// <summary>
/// What a grid-price provider may publish, checked before anything is stored. Slots are in order
/// and do not overlap; a gap just means no price is known there.
/// </summary>
public static class GridPriceRules
{
    /// <summary>The shortest slot: shorter ones are a clock error, not a price.</summary>
    public static readonly TimeSpan MinSlot = TimeSpan.FromMinutes(5);

    /// <summary>The longest slot.</summary>
    public static readonly TimeSpan MaxSlot = TimeSpan.FromMinutes(60);

    /// <summary>How far ahead of now a slot may end.</summary>
    public static readonly TimeSpan MaxAhead = TimeSpan.FromDays(7);

    /// <summary>How far before now a slot may start.</summary>
    public static readonly TimeSpan MaxBack = TimeSpan.FromDays(7);

    /// <summary>The most slots one publish may carry: 7 days of quarter hours is 672, each way.</summary>
    public const int MaxSlots = 2000;

    /// <summary>Returns every problem with <paramref name="slots"/>; empty when they can be stored.</summary>
    /// <param name="slots">As published, each with its offset as sent.</param>
    /// <param name="currency">What the provider says the prices are in.</param>
    /// <param name="expectedCurrency"><c>Tariff:Currency</c>.</param>
    /// <param name="now">When it was published.</param>
    public static IReadOnlyList<GridPriceProblem> Check(
        IReadOnlyList<GridPrice> slots, string? currency, string expectedCurrency, DateTimeOffset now)
    {
        var problems = new List<GridPriceProblem>();

        if (!string.Equals(currency?.Trim(), expectedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add(new(null, $"The prices are in {currency}, and Gleanvolt's are in {expectedCurrency}.",
                Phrase.Of("GridPrice.Currency", new PhraseArg.Text(currency ?? string.Empty), new PhraseArg.Text(expectedCurrency))));
        }

        if (slots.Count == 0)
        {
            problems.Add(new(null, "There are no slots.", Phrase.Of("GridPrice.Empty")));
            return problems;
        }

        if (slots.Count > MaxSlots)
        {
            problems.Add(new(null, $"There are {slots.Count} slots; at most {MaxSlots} are accepted.",
                Phrase.Of("GridPrice.TooMany", new PhraseArg.Number(slots.Count), new PhraseArg.Number(MaxSlots))));
            return problems;
        }

        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var n = new PhraseArg.Number(i + 1);

            if (slot.Start.Offset != TimeSpan.Zero || slot.End.Offset != TimeSpan.Zero)
            {
                problems.Add(new(i, $"Slot {i + 1} is not in UTC.", Phrase.Of("GridPrice.NotUtc", n)));
            }

            var length = slot.End - slot.Start;

            if (length < MinSlot)
            {
                problems.Add(new(i, $"Slot {i + 1} is shorter than {MinSlot.TotalMinutes:0} minutes.",
                    Phrase.Of("GridPrice.TooShort", n, new PhraseArg.Duration(MinSlot))));
            }
            else if (length > MaxSlot)
            {
                problems.Add(new(i, $"Slot {i + 1} is longer than {MaxSlot.TotalMinutes:0} minutes.",
                    Phrase.Of("GridPrice.TooLong", n, new PhraseArg.Duration(MaxSlot))));
            }

            if (slot.Import is null && slot.Export is null)
            {
                problems.Add(new(i, $"Slot {i + 1} has neither an import nor an export price.", Phrase.Of("GridPrice.NoDirection", n)));
            }
            else if (Absurd(slot.Import) || Absurd(slot.Export))
            {
                problems.Add(new(i, $"Slot {i + 1} has a price that cannot be right.", Phrase.Of("GridPrice.Price", n)));
            }

            if (slot.End > now + MaxAhead)
            {
                problems.Add(new(i, $"Slot {i + 1} ends more than {MaxAhead.TotalDays:0} days ahead.",
                    Phrase.Of("GridPrice.TooFarAhead", n, new PhraseArg.Duration(MaxAhead))));
            }

            if (slot.Start < now - MaxBack)
            {
                problems.Add(new(i, $"Slot {i + 1} starts more than {MaxBack.TotalDays:0} days ago.",
                    Phrase.Of("GridPrice.TooFarBack", n, new PhraseArg.Duration(MaxBack))));
            }

            if (i > 0)
            {
                var before = slots[i - 1];

                if (slot.Start < before.Start)
                {
                    problems.Add(new(i, $"Slot {i + 1} is out of order.", Phrase.Of("GridPrice.Order", n)));
                }
                else if (slot.Start < before.End)
                {
                    problems.Add(new(i, $"Slot {i + 1} overlaps the one before.", Phrase.Of("GridPrice.Overlap", n)));
                }
            }
        }

        return problems;
    }

    private static bool Absurd(GridSlotPrice? price) =>
        price is not null && (Math.Abs(price.SpotPerKwh ?? 0m) > 1_000_000m || Math.Abs(price.FinalPerKwh) > 1_000_000m);
}
