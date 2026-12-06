using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Providers.Client.ExportPrice;

/// <summary>What an export-price provider's author writes: what the grid pays for exported energy, on demand.</summary>
public interface IExportPriceSource
{
    /// <summary>
    /// Every price slot the source has, past (up to 7 days back) and future (up to 7 days ahead), in UTC
    /// slots, in <see cref="ExportPriceWelcome.Currency"/>.
    /// <see cref="ExportPriceData.InReplyTo"/> is filled in by the SDK.
    /// </summary>
    /// <param name="site">The installation's time zone and currency.</param>
    Task<ExportPriceData> GetPricesAsync(ExportPriceWelcome site, CancellationToken cancellationToken);
}

/// <summary>
/// The export-price kind's connection: publishes once after every accepted hello, answers every
/// <see cref="IExportPriceClient.RefreshRequested"/>, and can be asked to publish at any other time.
/// </summary>
public sealed class ExportPriceProviderConnection : ProviderConnection<ExportPriceWelcome>
{
    private readonly IExportPriceSource _source;

    public ExportPriceProviderConnection(IOptions<ProviderOptions> options, IExportPriceSource source, ILogger<ExportPriceProviderConnection> logger,
        ProviderCredentials? credentials = null)
        : base(options.Value, ExportPriceContract.HubPath, ExportPriceContract.Major, ExportPriceContract.Minor, logger, credentials)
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

    protected override Task OnWelcomedAsync(ExportPriceWelcome welcome, CancellationToken cancellationToken) =>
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
                Logger.LogInformation("Published {Count} export price slots.", data.Slots.Count);
            }
            else
            {
                Logger.LogWarning("Gleanvolt refused the export prices: {Problems}", string.Join(" ", result.Problems));
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning("Could not publish the export prices ({Reason}).", ex.Message);
            await ReportStatusAsync(new ProviderStatus(false, ex.Message), CancellationToken.None).ConfigureAwait(false);
            return null;
        }
    }
}

/// <summary>Registration.</summary>
public static class ExportPriceProviderServiceCollectionExtensions
{
    /// <summary>
    /// Runs an export-price provider in this host: <typeparamref name="TSource"/> supplies the data, and the
    /// connection to Gleanvolt runs as a hosted service. Resolve <see cref="ExportPriceProviderConnection"/>
    /// to publish unprompted.
    /// </summary>
    public static IServiceCollection AddGleanvoltExportPriceProvider<TSource>(this IServiceCollection services, Action<ProviderOptions> configure)
        where TSource : class, IExportPriceSource
    {
        services.Configure(configure);
        services.Configure<ProviderPageOptions>(options => options.Kind ??= ExportPriceContract.Kind);
        services.TryAddSingleton<ProviderCredentials>();
        services.AddSingleton<IExportPriceSource, TSource>();
        services.AddSingleton<ExportPriceProviderConnection>();
        services.AddHostedService(provider => provider.GetRequiredService<ExportPriceProviderConnection>());
        services.AddGleanvoltPairing(provider => provider.GetRequiredService<ExportPriceProviderConnection>().HubPath);
        return services;
    }
}
