using Gleanvolt.Hosting.Tariff.External;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Gleanvolt.Providers.Server;
using Microsoft.AspNetCore.SignalR;

namespace Gleanvolt.Hosting.ExportPrice;

/// <summary>
/// Asks the attached export-price provider for fresh prices every hour, through <c>IHubContext</c>, as
/// <see cref="HubTariffRequests"/> does for the tariff: the request is written and the answer is a publish
/// of its own. With no session attached it does nothing.
/// </summary>
internal sealed class ExportPriceRefreshWorker(IServiceProvider services, TimeProvider time) : BackgroundService
{
    /// <summary>How often the provider is asked.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>How long a provider has to answer.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    internal async Task RefreshOnceAsync(CancellationToken cancellationToken)
    {
        var sessions = services.GetRequiredService<ExternalProviderRegistry>().For(ExportPriceContract.Kind);

        if (sessions?.BeginRequest(Timeout) is not { } request)
        {
            return;
        }

        await services.GetRequiredService<IHubContext<ExportPriceHub, IExportPriceClient>>()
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
                services.GetService<ILogger<ExportPriceRefreshWorker>>()?.LogWarning("Could not ask the export price provider ({Reason}).", ex.Message);
            }
        }
    }
}
