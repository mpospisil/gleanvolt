using Gleanvolt.Hosting.Tariff.External;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.GridPrice;
using Gleanvolt.Providers.Server;
using Microsoft.AspNetCore.SignalR;

namespace Gleanvolt.Hosting.GridPrices;

/// <summary>
/// Asks the attached grid-price provider for fresh prices every hour, through <c>IHubContext</c>, as
/// <see cref="HubTariffRequests"/> does for the tariff: the request is written and the answer is a publish
/// of its own. With no session attached it does nothing.
/// </summary>
internal sealed class GridPriceRefreshWorker(IServiceProvider services, TimeProvider time) : BackgroundService
{
    /// <summary>How often the provider is asked.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>How long a provider has to answer.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    internal async Task RefreshOnceAsync(CancellationToken cancellationToken)
    {
        var sessions = services.GetRequiredService<ExternalProviderRegistry>().For(GridPriceContract.Kind);

        if (sessions?.BeginRequest(Timeout) is not { } request)
        {
            return;
        }

        await services.GetRequiredService<IHubContext<GridPriceHub, IGridPriceClient>>()
            .Clients.Client(request.ConnectionId)
            .RefreshRequested(new RefreshRequest(request.Id, time.GetUtcNow()))
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
                await RefreshOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A connection that dropped between the check and the write: the next hour asks again.
                services.GetService<ILogger<GridPriceRefreshWorker>>()?.LogWarning("Could not ask the grid price provider ({Reason}).", ex.Message);
            }
        }
    }
}
