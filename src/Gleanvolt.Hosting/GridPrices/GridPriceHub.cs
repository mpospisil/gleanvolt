using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Tariff.External;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.GridPrice;
using Gleanvolt.Providers.Server;
using CoreGridPrice = Gleanvolt.Core.Models.GridPrice;
using CoreSlotPrice = Gleanvolt.Core.Models.GridSlotPrice;

namespace Gleanvolt.Hosting.GridPrices;

/// <summary>
/// The grid-price hub: a provider publishes what each kWh bought from or sold to the grid is worth, and once it passes
/// <see cref="GridPriceRules"/> it is stored beside the energy intervals. Nothing waits for the provider;
/// the one that said hello first is remembered, so a second one is refused until the owner forgets it.
/// </summary>
public sealed class GridPriceHub(
    ExternalProviderRegistry registry,
    ProviderHostInfo host,
    IGridPriceStore store,
    ITariffEditor editor,
    TimeProvider time,
    ILogger<GridPriceHub>? logger = null)
    : ProviderHub<IGridPriceClient, GridPriceWelcome>(registry, host), IGridPriceHub
{
    /// <summary>The kind, as registered.</summary>
    public static ProviderKind Kind { get; } = new(
        GridPriceContract.Kind,
        "Grid price",
        GridPriceContract.Major,
        GridPriceContract.Minor,
        GridPriceContract.HubPath,
        _ => true)
    {
        RemembersProvider = true,
    };

    protected override GridPriceWelcome CreateWelcome() => new()
    {
        TimeZone = TariffHub.IanaId(time.LocalTimeZone),
        Currency = editor.Currency,
    };

    public async Task<PublishResult> Publish(GridPriceData data)
    {
        RequireAttached();

        var currency = data?.Currency?.Trim().ToUpperInvariant() ?? string.Empty;
        var slots = (data?.Slots ?? [])
            .Select(slot => new CoreGridPrice(slot.Start, slot.End, currency, Core(slot.Import), Core(slot.Export)))
            .ToList();
        var now = time.GetUtcNow();
        var problems = GridPriceRules.Check(slots, data?.Currency, editor.Currency, now);

        if (problems.Count > 0)
        {
            var messages = problems.Select(problem => problem.Message).ToList();
            Sessions.DataRefused(data?.InReplyTo, messages, [.. problems.Select(problem => problem.Phrase)]);
            return PublishResult.Refused(messages);
        }

        try
        {
            var origin = new GridPriceOrigin(Sessions.Status.ProviderId ?? "?", data!.IssuedAt);
            await store.UpsertAsync(slots, origin, now, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "The grid prices could not be stored.");
            var message = "Gleanvolt could not store the prices.";
            Sessions.DataRefused(data!.InReplyTo, [message], [Phrase.Of("GridPrice.Store")]);
            return PublishResult.Refused([message]);
        }

        Sessions.DataAccepted(data.InReplyTo);
        return PublishResult.Ok;
    }

    private static CoreSlotPrice? Core(Gleanvolt.Providers.Contracts.GridPrice.GridSlotPrice? price) =>
        price is null ? null : new CoreSlotPrice(price.SpotPerKwh, price.FinalPerKwh);
}
