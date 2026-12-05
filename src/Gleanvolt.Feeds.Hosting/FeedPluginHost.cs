using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.ExportPrice;
using Gleanvolt.Providers.Client.SolarForecast;
using Gleanvolt.Providers.Client.Tariff;
using Gleanvolt.Providers.Client.Weather;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.ExportPrice;
using Gleanvolt.Providers.Contracts.SolarForecast;
using Gleanvolt.Providers.Contracts.Tariff;
using Gleanvolt.Providers.Contracts.Weather;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gleanvolt.Feeds;

/// <summary>
/// The host every feed plugin runs in: the shared plugin host (<see cref="PluginWebHost"/>: configuration, the page
/// Gleanvolt frames, pairing, the data directory) with the feed's own parts on it: the kind's provider, the page's view
/// of its connection, and the status reporter. One builder per kind; the rest is the same for all three.
/// </summary>
public static class FeedPluginHost
{
    /// <summary>
    /// A builder for the weather plugin <paramref name="plugin"/> whose feed is <typeparamref name="TFeed"/>. The plugin
    /// adds its own services (its client for the service, its key) before <see cref="Build"/>.
    /// </summary>
    public static WebApplicationBuilder CreateWeatherBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, IWeatherSource =>
        CreateBuilder<TFeed, IWeatherSource, WeatherProviderConnection, WeatherWelcome>(
            args, plugin, (services, configure) => services.AddGleanvoltWeatherProvider<TFeed>(configure));

    /// <summary>A builder for the solar-forecast plugin <paramref name="plugin"/>, as <see cref="CreateWeatherBuilder"/>.</summary>
    public static WebApplicationBuilder CreateSolarForecastBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, ISolarForecastSource =>
        CreateBuilder<TFeed, ISolarForecastSource, SolarForecastProviderConnection, SolarForecastWelcome>(
            args, plugin, (services, configure) => services.AddGleanvoltSolarForecastProvider<TFeed>(configure));

    /// <summary>A builder for the tariff plugin <paramref name="plugin"/>, as <see cref="CreateWeatherBuilder"/>.</summary>
    public static WebApplicationBuilder CreateTariffBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, ITariffSource =>
        CreateBuilder<TFeed, ITariffSource, TariffProviderConnection, TariffWelcome>(
            args, plugin, (services, configure) => services.AddGleanvoltTariffProvider<TFeed>(configure));

    /// <summary>A builder for the export-price plugin <paramref name="plugin"/>, as <see cref="CreateWeatherBuilder"/>.</summary>
    public static WebApplicationBuilder CreateExportPriceBuilder<TFeed>(string[] args, PluginInfo plugin)
        where TFeed : PluginFeed, IExportPriceSource =>
        CreateBuilder<TFeed, IExportPriceSource, ExportPriceProviderConnection, ExportPriceWelcome>(
            args, plugin, (services, configure) => services.AddGleanvoltExportPriceProvider<TFeed>(configure));

    /// <summary>The plugin's application: the page, guarded by Gleanvolt's ticket.</summary>
    public static WebApplication Build(WebApplicationBuilder builder) => PluginWebHost.Build(builder);

    private static WebApplicationBuilder CreateBuilder<TFeed, TSource, TConnection, TWelcome>(
        string[] args, PluginInfo plugin, Action<IServiceCollection, Action<ProviderOptions>> addProvider)
        where TFeed : PluginFeed, TSource
        where TSource : class
        where TConnection : ProviderConnection<TWelcome>
        where TWelcome : Welcome
    {
        ArgumentNullException.ThrowIfNull(plugin);
        var builder = PluginWebHost.CreateBuilder(args, plugin, addProvider);

        // The feed the SDK asks is the one the page shows and the reporter reads.
        builder.Services.AddSingleton(provider => (TFeed)provider.GetRequiredService<TSource>());
        builder.Services.AddSingleton<PluginFeed>(provider => provider.GetRequiredService<TFeed>());
        builder.Services.AddSingleton(provider => FeedConnection.Over(provider.GetRequiredService<TConnection>()));
        builder.Services.AddHostedService(provider => new PluginStatusReporter<TWelcome>(
            provider.GetRequiredService<TConnection>(),
            provider.GetRequiredService<PluginFeed>(),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<PluginStatusReporter<TWelcome>>()));

        return builder;
    }
}
