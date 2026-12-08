using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Providers.Contracts.Inverter;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// Whether Gleanvolt can read the inverter behind its plugin, from each poll's read: available at the first good
/// read, unavailable once reads have failed for <see cref="ExternalInverterOptions.UnavailableAfter"/>, with why.
/// The grace period covers a plugin reconnecting and the seconds after a start before it attaches.
/// </summary>
public sealed class InverterAvailabilityMonitor : IInverterAvailability
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _grace;
    private readonly Func<ExternalProviderStatus?> _plugin;
    private readonly ILogger<InverterAvailabilityMonitor> _logger;
    private readonly Lock _gate = new();
    private InverterAvailability _current = InverterAvailability.Ready;
    private DateTimeOffset? _unavailableSince;

    public InverterAvailabilityMonitor(
        TimeProvider time,
        IOptions<ExternalInverterOptions> options,
        IServiceProvider services,
        ILogger<InverterAvailabilityMonitor> logger)
        : this(
            time,
            options.Value.UnavailableAfter,
            () => services.GetService<IExternalProviders>()?.Find(InverterContract.Kind),
            logger)
    {
    }

    internal InverterAvailabilityMonitor(
        TimeProvider time,
        TimeSpan grace,
        Func<ExternalProviderStatus?> plugin,
        ILogger<InverterAvailabilityMonitor> logger)
    {
        _time = time;
        _grace = grace < TimeSpan.Zero ? TimeSpan.Zero : grace;
        _plugin = plugin;
        _logger = logger;
    }

    public InverterAvailability Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event Action? Changed;

    /// <summary>A poll's read: <paramref name="readError"/> null for a good one, else why it failed.</summary>
    public InverterAvailability Observe(string? readError)
    {
        var now = _time.GetUtcNow();
        InverterAvailability next;
        InverterAvailability previous;

        lock (_gate)
        {
            previous = _current;

            if (readError is null)
            {
                _unavailableSince = null;
                next = InverterAvailability.Ready;
            }
            else
            {
                var since = _unavailableSince ??= now;
                next = now - since >= _grace ? Assess(readError) with { Since = since } : InverterAvailability.Ready;
            }

            _current = next;
        }

        if (next.State != previous.State || next.Reason != previous.Reason)
        {
            if (next.Available)
            {
                _logger.LogInformation("The inverter is available again.");
            }
            else
            {
                _logger.LogWarning("The inverter is unavailable ({State}) since {Since:HH:mm:ss}: {Reason}", next.State, next.Since, next.Reason);
            }

            Changed?.Invoke();
        }

        return next;
    }

    // What is wrong: the plugin's own state first, which says more than a failed read does.
    private InverterAvailability Assess(string readError)
    {
        if (_plugin() is { } plugin)
        {
            if (plugin.State != ExternalProviderState.Connected)
            {
                if (plugin.LastRefusal is { } refusal)
                {
                    var phrase = Phrase.Of("Inverter.PluginRefused", new PhraseArg.Text(refusal.ProviderName),
                        new PhraseArg.Said(refusal.Phrases is [{ } only] ? only : null, refusal.Reason));
                    return new InverterAvailability(
                        InverterAvailabilityState.NeedsOwner, $"Gleanvolt refused the inverter plugin {refusal.ProviderName}: {refusal.Reason}", phrase);
                }

                return new InverterAvailability(
                    InverterAvailabilityState.NoPlugin, "No inverter plugin is connected.", Phrase.Of("Inverter.NoPlugin"));
            }

            if (plugin.Healthy == false)
            {
                var said = plugin.StatusSaid;
                var detail = said?.English ?? "it gave no reason";
                return new InverterAvailability(
                    plugin.NeedsOwner ? InverterAvailabilityState.NeedsOwner : InverterAvailabilityState.Error,
                    $"The inverter plugin {plugin.ProviderName} reports a problem: {detail}",
                    Phrase.Of("Inverter.PluginUnhealthy", new PhraseArg.Text(plugin.ProviderName ?? plugin.ProviderId ?? string.Empty),
                        new PhraseArg.Said(said?.Phrase, detail)));
            }
        }

        return new InverterAvailability(
            InverterAvailabilityState.Error,
            $"Gleanvolt can't read the inverter: {readError}",
            Phrase.Of("Inverter.Unreadable", new PhraseArg.Said(null, readError)));
    }
}
