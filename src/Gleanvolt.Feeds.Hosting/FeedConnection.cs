using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Contracts;

namespace Gleanvolt.Feeds;

/// <summary>
/// The kind's connection to Gleanvolt as the page needs it, without its welcome type: one frame draws the weather's,
/// the solar forecast's and the tariff's.
/// </summary>
public sealed class FeedConnection
{
    private readonly Func<bool> _isAttached;

    private FeedConnection(Func<bool> isAttached) => _isAttached = isAttached;

    /// <summary>Whether Gleanvolt has welcomed the feed and the session is up.</summary>
    public bool IsAttached => _isAttached();

    /// <summary>Gleanvolt welcomed the feed: on every hello, the first and every reconnect.</summary>
    public event Action? Changed;

    /// <summary>The page's view of <paramref name="connection"/>.</summary>
    internal static FeedConnection Over<TWelcome>(ProviderConnection<TWelcome> connection)
        where TWelcome : Welcome
    {
        ArgumentNullException.ThrowIfNull(connection);
        var feed = new FeedConnection(() => connection.IsAttached);
        connection.Welcomed += _ => feed.Changed?.Invoke();
        return feed;
    }
}
