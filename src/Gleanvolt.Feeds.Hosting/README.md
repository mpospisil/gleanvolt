# Gleanvolt.Feeds.Hosting

Write a weather, solar-forecast, tariff or export-price plugin for [Gleanvolt](https://github.com/mpospisil/gleanvolt) in your own
repository. Gleanvolt asks for the data when it needs it (the weather when it records a charging session, the forecast
the tariff and the export price when it plans); your plugin reads it from its service. This package is everything else: the host on
[`Gleanvolt.Plugins.Hosting`](https://www.nuget.org/packages/Gleanvolt.Plugins.Hosting) (it starts before Gleanvolt,
finds it, and waits for the owner to accept it on Settings → Plugins), the page Gleanvolt frames, in English and Czech,
saved settings, and the feed's base with the status Gleanvolt shows.

## A plugin in three files

`MyWeather.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Gleanvolt.Feeds.Hosting" Version="1.3.3" />
  </ItemGroup>
</Project>
```

`Program.cs`: what the plugin is, and which kind.

```csharp
using Gleanvolt.Feeds;

var plugin = new PluginInfo("my-weather", "My weather", "MyWeather", Port: 8130);
var builder = FeedPluginHost.CreateWeatherBuilder<MyWeather>(args, plugin);
builder.Services.AddHttpClient();
FeedPluginHost.Build(builder).Run();
```

`CreateSolarForecastBuilder`, `CreateTariffBuilder` and `CreateExportPriceBuilder` are the same for the other three kinds.

`MyWeather.cs`: the feed, read from its service when Gleanvolt asks.

```csharp
using Gleanvolt.Feeds;
using Gleanvolt.Providers.Client.Weather;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Weather;

public sealed class MyWeather(PluginSettings settings, IHttpClientFactory http, TimeProvider time) : PluginFeed, IWeatherSource
{
    public async Task<WeatherData?> GetReadingAsync(WeatherSite site, CancellationToken cancellationToken)
    {
        if (settings.Get("apiKey").Current is not { } key)
        {
            NeedsOwner(new Words("Enter the API key on this page.", "Zadejte na této stránce klíč API."), ProviderStatusCodes.NotSetUp);
            return null;
        }

        try
        {
            var reading = await ReadAsync(http.CreateClient(), key, site, cancellationToken);
            Healthy();
            Published(time.GetUtcNow());
            return reading;
        }
        catch (HttpRequestException ex)
        {
            Unhealthy(new Words($"The service could not be reached: {ex.Message}", $"Služba není dostupná: {ex.Message}"),
                ProviderStatusCodes.Unreachable);
            return null;
        }
    }

    // ...
}
```

The page is a Razor component at `/` that renders `<FeedFrame>` with your own view of the data and your own
`Settings` (the key, an account). Its `_Imports.razor` names the frame's namespace, since Razor finds components only
through its own `@using`:

```razor
@using Gleanvolt.Feeds
@using Gleanvolt.Feeds.Components
```

In C#, `using Gleanvolt.Feeds;` is all a plugin needs: the package also puts the shared host's namespace,
`Gleanvolt.Plugins` (`PluginInfo`, `PluginSettings`, `Words`), in scope.

## The status

The feed says how its last request went: `Healthy()`, `NeedsOwner(words, code)` when the owner must act on the page,
or `Unhealthy(words, code)` when the next request may heal it. Gleanvolt is told after every hello and whenever it
changes, in both languages, and the page shows it in the viewer's. `Published(at)`, with the time it answered (the
clock's now, not the data's own time), puts Last sent on the page.

A kind whose answer cannot be empty (the solar forecast, the tariff, the export price) throws when it has nothing to
send. Set the status first: when it already says something is wrong, Gleanvolt keeps it, "needs the owner" and its code
included, rather than the exception's bare message. A source that throws while healthy is reported with the message.

MIT.
