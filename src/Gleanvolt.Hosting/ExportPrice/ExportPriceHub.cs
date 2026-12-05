using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Tariff.External;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Gleanvolt.Providers.Server;
using CorePrice = Gleanvolt.Core.Models.ExportPrice;

namespace Gleanvolt.Hosting.ExportPrice;

/// <summary>
/// The export-price hub: a provider publishes what the grid pays for each exported kWh, and once it passes
/// <see cref="ExportPriceRules"/> it is stored beside the energy intervals. Nothing waits for the provider;
/// the one that said hello first is remembered, so a second one is refused until the owner forgets it.
/// </summary>
public sealed class ExportPriceHub(
    ExternalProviderRegistry registry,
    ProviderHostInfo host,
    IExportPriceStore store,
    ITariffEditor editor,
    TimeProvider time,
    ILogger<ExportPriceHub>? logger = null)
    : ProviderHub<IExportPriceClient, ExportPriceWelcome>(registry, host), IExportPriceHub
{
    /// <summary>The kind, as registered.</summary>
    public static ProviderKind Kind { get; } = new(
        ExportPriceContract.Kind,
        "Export price",
        ExportPriceContract.Major,
        ExportPriceContract.Minor,
        ExportPriceContract.HubPath,
        _ => true)
    {
        RemembersProvider = true,
    };

    protected override ExportPriceWelcome CreateWelcome() => new()
    {
        TimeZone = TariffHub.IanaId(time.LocalTimeZone),
        Currency = editor.Currency,
    };

    public async Task<PublishResult> Publish(ExportPriceData data)
    {
        RequireAttached();

        var slots = (data?.Slots ?? [])
            .Select(slot => new CorePrice(slot.Start, slot.End, slot.PricePerKwh, data!.Currency?.Trim().ToUpperInvariant() ?? string.Empty))
            .ToList();
        var now = time.GetUtcNow();
        var problems = ExportPriceRules.Check(slots, data?.Currency, editor.Currency, now);

        if (problems.Count > 0)
        {
            var messages = problems.Select(problem => problem.Message).ToList();
            Sessions.DataRefused(data?.InReplyTo, messages, [.. problems.Select(problem => problem.Phrase)]);
            return PublishResult.Refused(messages);
        }

        try
        {
            var origin = new ExportPriceOrigin(Sessions.Status.ProviderName ?? Sessions.Status.ProviderId ?? "?", data!.IssuedAt);
            await store.UpsertAsync(slots, origin, now, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "The export prices could not be stored.");
            var message = "Gleanvolt could not store the prices.";
            Sessions.DataRefused(data!.InReplyTo, [message], [Phrase.Of("ExportPrice.Store")]);
            return PublishResult.Refused([message]);
        }

        Sessions.DataAccepted(data.InReplyTo);
        return PublishResult.Ok;
    }
}
