using Gleanvolt.Providers.Contracts;

namespace Gleanvolt.Feeds;

/// <summary>
/// What a feed plugin's author extends, beside the kind's source (<c>IWeatherSource</c>, <c>ISolarForecastSource</c>,
/// <c>ITariffSource</c> or <c>IExportPriceSource</c>): the status every feed shows on its page and reports to Gleanvolt, and when it last sent. The
/// SDK asks the source whenever Gleanvolt wants data; the feed says how that went with <see cref="Healthy"/>,
/// <see cref="NeedsOwner"/> or <see cref="Unhealthy"/>, and <see cref="Published"/> once it has answered.
/// </summary>
public abstract class PluginFeed : IPluginStatus
{
    /// <summary>The status, when it was last sent, or something of the plugin's own changed.</summary>
    public event Action? Changed;

    /// <summary>The status Gleanvolt is told, or null before the feed has said one.</summary>
    public ProviderStatus? Status { get; private set; }

    /// <summary>The status in the viewer's language, when it is not healthy.</summary>
    public Words? StatusWords { get; private set; }

    /// <summary>When the feed last answered Gleanvolt, or null before the first time.</summary>
    public DateTimeOffset? LastPublishedAt { get; private set; }

    /// <summary>The feed reads its service fine.</summary>
    protected void Healthy() => SetStatus(new ProviderStatus(true), null);

    /// <summary>
    /// The owner is needed, in both languages, with Gleanvolt's code for it: an API key not entered
    /// (<see cref="ProviderStatusCodes.NotSetUp"/>), a sign-in (<see cref="ProviderStatusCodes.NeedsSignIn"/>).
    /// </summary>
    protected void NeedsOwner(Words what, string code) => Problem(what, code, needsOwner: true);

    /// <summary>
    /// Something is wrong that the owner need not act on, in both languages, with Gleanvolt's code for it: the service
    /// unreachable (<see cref="ProviderStatusCodes.Unreachable"/>). The next request may heal it.
    /// </summary>
    protected void Unhealthy(Words what, string code) => Problem(what, code, needsOwner: false);

    /// <summary>
    /// The feed answered Gleanvolt at <paramref name="at"/>: when it sent, the clock's now, not when its data was observed
    /// or issued. The page shows it as Last sent.
    /// </summary>
    protected void Published(DateTimeOffset at)
    {
        LastPublishedAt = at;
        RaiseChanged();
    }

    /// <summary>Tells the page something of the plugin's own changed.</summary>
    protected void RaiseChanged() => Changed?.Invoke();

    private void Problem(Words what, string code, bool needsOwner)
    {
        ArgumentNullException.ThrowIfNull(what);
        SetStatus(new ProviderStatus(false, what.En, NeedsOwner: needsOwner, Code: code, Messages: what.All), what);
    }

    private void SetStatus(ProviderStatus status, Words? words)
    {
        Status = status;
        StatusWords = words;
        RaiseChanged();
    }
}
