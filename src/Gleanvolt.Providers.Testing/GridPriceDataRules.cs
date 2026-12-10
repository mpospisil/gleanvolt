using Gleanvolt.Providers.Contracts.GridPrice;

namespace Gleanvolt.Providers.Testing;

/// <summary>
/// Gleanvolt's checks on published grid prices (GridPriceRules, in a package this one can't use), in English
/// only, so a plugin's own tests can tell whether Gleanvolt would take what its source returns. A test in Gleanvolt
/// compares the two, so they don't drift apart.
/// </summary>
public static class GridPriceDataRules
{
    private static readonly TimeSpan MinSlot = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxSlot = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan MaxAhead = TimeSpan.FromDays(7);
    private static readonly TimeSpan MaxBack = TimeSpan.FromDays(7);
    private const int MaxSlots = 2000;

    /// <summary>Every problem Gleanvolt would find with <paramref name="data"/>; empty when it would be stored.</summary>
    /// <param name="data">What the source returned.</param>
    /// <param name="expectedCurrency">The installation's currency, from <see cref="GridPriceWelcome.Currency"/>.</param>
    /// <param name="now">When it is published.</param>
    public static IReadOnlyList<string> Check(GridPriceData data, string expectedCurrency, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(data);
        var slots = data.Slots;
        var problems = new List<string>();

        if (!string.Equals(data.Currency?.Trim(), expectedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"The prices are in {data.Currency}, and Gleanvolt's are in {expectedCurrency}.");
        }

        if (slots.Count == 0)
        {
            problems.Add("There are no slots.");
            return problems;
        }

        if (slots.Count > MaxSlots)
        {
            problems.Add($"There are {slots.Count} slots; at most {MaxSlots} are accepted.");
            return problems;
        }

        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];

            if (slot.Start.Offset != TimeSpan.Zero || slot.End.Offset != TimeSpan.Zero)
            {
                problems.Add($"Slot {i + 1} is not in UTC.");
            }

            var length = slot.End - slot.Start;

            if (length < MinSlot)
            {
                problems.Add($"Slot {i + 1} is shorter than {MinSlot.TotalMinutes:0} minutes.");
            }
            else if (length > MaxSlot)
            {
                problems.Add($"Slot {i + 1} is longer than {MaxSlot.TotalMinutes:0} minutes.");
            }

            if (slot.Import is null && slot.Export is null)
            {
                problems.Add($"Slot {i + 1} has neither an import nor an export price.");
            }
            else if (Absurd(slot.Import) || Absurd(slot.Export))
            {
                problems.Add($"Slot {i + 1} has a price that cannot be right.");
            }

            if (slot.End > now + MaxAhead)
            {
                problems.Add($"Slot {i + 1} ends more than {MaxAhead.TotalDays:0} days ahead.");
            }

            if (slot.Start < now - MaxBack)
            {
                problems.Add($"Slot {i + 1} starts more than {MaxBack.TotalDays:0} days ago.");
            }

            if (i > 0)
            {
                var before = slots[i - 1];

                if (slot.Start < before.Start)
                {
                    problems.Add($"Slot {i + 1} is out of order.");
                }
                else if (slot.Start < before.End)
                {
                    problems.Add($"Slot {i + 1} overlaps the one before.");
                }
            }
        }

        return problems;
    }

    private static bool Absurd(GridSlotPrice? price) =>
        price is not null && (Math.Abs(price.SpotPerKwh) > 1_000_000m || Math.Abs(price.FinalPerKwh) > 1_000_000m);
}
