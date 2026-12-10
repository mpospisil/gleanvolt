using Gleanvolt.Providers.Client.GridPrice;
using Gleanvolt.Providers.Contracts.GridPrice;

namespace Gleanvolt.Hosting.Tests.Fixtures;

/// <summary>
/// Eight quarter hours from 09:00 UTC on 2026-12-05, exported at 1.00 to 1.70 (spot 0.30 more) and, when
/// <see cref="WithImport"/>, imported at 2.00 to 2.70 (spot 0.40 less), in <see cref="Currency"/>. Counts its calls,
/// and throws <see cref="Failure"/> when that is set. <see cref="Slots"/> replaces the eight when set.
/// </summary>
public sealed class SampleGridPrice : IGridPriceSource
{
    public static readonly DateTimeOffset First = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    private int _calls;

    /// <summary>What the prices claim to be in.</summary>
    public string Currency { get; set; } = "CZK";

    /// <summary>Whether the slots price import too.</summary>
    public bool WithImport { get; set; }

    /// <summary>Published instead of the eight, when set.</summary>
    public IReadOnlyList<GridPriceSlot>? Slots { get; set; }

    /// <summary>Thrown by the next and every later call, when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>How many times the source was asked.</summary>
    public int Calls => Volatile.Read(ref _calls);

    public Task<GridPriceData> GetPricesAsync(GridPriceWelcome site, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);

        if (Failure is not null)
        {
            throw Failure;
        }

        var slots = Slots ?? Enumerable.Range(0, 8)
            .Select(i => new GridPriceSlot(
                First.AddMinutes(15 * i),
                First.AddMinutes(15 * (i + 1)),
                WithImport ? new GridSlotPrice(1.60m + 0.10m * i, 2.00m + 0.10m * i) : null,
                new GridSlotPrice(1.30m + 0.10m * i, 1.00m + 0.10m * i)))
            .ToList();

        return Task.FromResult(new GridPriceData(First, null, Currency, slots));
    }
}
