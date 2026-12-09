using Gleanvolt.Providers.Client.Inverter;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Gleanvolt.Inverters;

/// <summary>
/// An inverter plugin's host: the shared plugin host (configuration, the page guarded by Gleanvolt's ticket, pairing),
/// the inverter's connection to Gleanvolt, the plugin's <typeparamref name="TInverter"/> as its source, its status
/// reported to Gleanvolt, the state store, and the recording and the register snapshot for testers.
/// </summary>
public static class PluginHost
{
    /// <summary>The builder, with everything an inverter plugin shares registered. Add the plugin's own services, then <see cref="Build"/>.</summary>
    public static WebApplicationBuilder CreateBuilder<TInverter>(string[] args, PluginInfo plugin)
        where TInverter : PluginInverter
    {
        ArgumentNullException.ThrowIfNull(plugin);

        if (plugin.DefaultDevicePort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(
                nameof(plugin),
                plugin.DefaultDevicePort,
                $"An inverter plugin's PluginInfo needs DefaultDevicePort, the inverter's own port (502 for Modbus TCP); {plugin.ProviderId} has {plugin.DefaultDevicePort}.");
        }

        var builder = PluginWebHost.CreateBuilder(args, plugin,
            (services, configure) => services.AddGleanvoltInverterProvider<TInverter>(configure));

        builder.Services.AddSingleton<DeviceRecorder>();
        builder.Services.AddSingleton<GleanvoltSession>();
        builder.Services.AddSingleton<DeviceStateStore>();

        builder.Services.AddSingleton(provider => (TInverter)provider.GetRequiredService<IInverterSource>());
        builder.Services.AddSingleton<PluginInverter>(provider => provider.GetRequiredService<TInverter>());
        builder.Services.AddHostedService<StatusReporter>();
        builder.Services.AddHostedService<InverterLifetime>();

        return builder;
    }

    /// <summary>The app: the page, and the recording's and the snapshot's downloads.</summary>
    public static WebApplication Build(WebApplicationBuilder builder) =>
        PluginWebHost.Build(builder, app =>
        {
            var plugin = app.Services.GetRequiredService<PluginInfo>();

            app.MapGet("/recording", (DeviceRecorder recorder, PluginSettings settings) =>
                Results.File(
                    System.Text.Encoding.UTF8.GetBytes(recorder.ToJson(plugin.ProviderId, plugin.Version, new { address = settings.Address.Current })),
                    "application/json",
                    $"{plugin.ProviderId}-recording.json"));

            app.MapSnapshot();
        });
}
