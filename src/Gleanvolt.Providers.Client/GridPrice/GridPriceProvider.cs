using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.GridPrice;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Providers.Client.GridPrice;

/// <summary>What a grid-price provider's author writes: what grid energy costs and earns, slot by slot, on demand.</summary>
public interface IGridPriceSource
{
    /// <summary>
    /// Every price slot the source has, past (up to 7 days back) and future (up to 7 days ahead), in UTC
    /// slots, in <see cref="GridPriceWelcome.Currency"/>.
    /// <see cref="GridPriceData.InReplyTo"/> is filled in by the SDK.
    /// </summary>
    /// <param name="site">The installation's time zone and currency.</param>
    Task<GridPriceData> GetPricesAsync(GridPriceWelcome site, CancellationToken cancellationToken);
}

/// <summary>
/// The grid-price kind's connection: publishes once after every accepted hello, answers every
/// <see cref="IGridPriceClient.RefreshRequested"/>, and can be asked to publish at any other time.
/// </summary>
public sealed class GridPriceProviderConnection : ProviderConnection<GridPriceWelcome>
{
    private readonly IGridPriceSource _source;

    public GridPriceProviderConnection(IOptions<ProviderOptions> options, IGridPriceSource source, ILogger<GridPriceProviderConnection> logger,
        ProviderCredentials? credentials = null)
        : base(options.Value, GridPriceContract.HubPath, GridPriceContract.Major, GridPriceContract.Minor, logger, credentials)
    {
        _source = source;
    }

    /// <summary>
    /// Asks the source and publishes, unprompted: for a provider whose data changes on its own
    /// schedule, such as day-ahead prices. Null when no session is attached.
    /// </summary>
    public Task<PublishResult?> PublishNowAsync(CancellationToken cancellationToken = default) => PublishAsync(null, cancellationToken);

    protected override void OnConfigure(HubConnection connection) =>
        connection.On<RefreshRequest>(ProviderMethods.RefreshRequested, request =>
        {
            // Answered from a task of its own: the receive loop is not held while the source works.
            _ = Task.Run(() => PublishAsync(request.Id, CancellationToken.None));
            return Task.CompletedTask;
        });

    protected override Task OnWelcomedAsync(GridPriceWelcome welcome, CancellationToken cancellationToken) =>
        PublishAsync(null, cancellationToken);

    private async Task<PublishResult?> PublishAsync(RequestId? inReplyTo, CancellationToken cancellationToken)
    {
        if (Welcome is not { } site || !IsAttached)
        {
            return null;
        }

        try
        {
            var data = await _source.GetPricesAsync(site, cancellationToken).ConfigureAwait(false);
            var result = await Connection.InvokeAsync<PublishResult>(
                ProviderMethods.Publish, data with { InReplyTo = inReplyTo }, cancellationToken).ConfigureAwait(false);

            if (result.Accepted)
            {
                Logger.LogInformation("Published {Count} grid price slots.", data.Slots.Count);
            }
            else
            {
                Logger.LogWarning("Gleanvolt refused the grid prices: {Problems}", string.Join(" ", result.Problems));
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning("Could not publish the grid prices ({Reason}).", ex.Message);
            await ReportSourceFailureAsync(_source, ex).ConfigureAwait(false);
            return null;
        }
    }
}

/// <summary>Registration.</summary>
public static class GridPriceProviderServiceCollectionExtensions
{
    /// <summary>
    /// Runs a grid-price provider in this host: <typeparamref name="TSource"/> supplies the data, and the
    /// connection to Gleanvolt runs as a hosted service. Resolve <see cref="GridPriceProviderConnection"/>
    /// to publish unprompted.
    /// </summary>
    public static IServiceCollection AddGleanvoltGridPriceProvider<TSource>(this IServiceCollection services, Action<ProviderOptions> configure)
        where TSource : class, IGridPriceSource
    {
        services.Configure(configure);
        services.Configure<ProviderPageOptions>(options => options.Kind ??= GridPriceContract.Kind);
        services.TryAddSingleton<ProviderCredentials>();
        services.AddSingleton<IGridPriceSource, TSource>();
        services.AddSingleton<GridPriceProviderConnection>();
        services.AddHostedService(provider => provider.GetRequiredService<GridPriceProviderConnection>());
        services.AddGleanvoltPairing(provider => provider.GetRequiredService<GridPriceProviderConnection>().HubPath);
        return services;
    }
}
