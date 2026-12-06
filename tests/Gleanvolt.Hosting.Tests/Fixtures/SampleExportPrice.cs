using Gleanvolt.Providers.Client.ExportPrice;
using Gleanvolt.Providers.Contracts.ExportPrice;

namespace Gleanvolt.Hosting.Tests.Fixtures;

/// <summary>
/// Eight quarter hours from 09:00 UTC on 2026-12-05, 1.00 to 1.70, in <see cref="Currency"/>. Counts its
/// calls, and throws <see cref="Failure"/> when that is set.
/// </summary>
public sealed class SampleExportPrice : IExportPriceSource
{
    public static readonly DateTimeOffset First = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    private int _calls;

    /// <summary>What the prices claim to be in.</summary>
    public string Currency { get; set; } = "CZK";

    /// <summary>Thrown by the next and every later call, when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>How many times the source was asked.</summary>
    public int Calls => Volatile.Read(ref _calls);

    public Task<ExportPriceData> GetPricesAsync(ExportPriceWelcome site, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);

        if (Failure is not null)
        {
            throw Failure;
        }

        var slots = Enumerable.Range(0, 8)
            .Select(i => new ExportPriceSlot(First.AddMinutes(15 * i), First.AddMinutes(15 * (i + 1)), 1.00m + 0.10m * i))
            .ToList();

        return Task.FromResult(new ExportPriceData(First, null, Currency, slots));
    }
}
