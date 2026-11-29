using System.Net;
using Bunit;
using System.Text.RegularExpressions;
using Gleanvolt.Cars;
using Gleanvolt.Cars.Components;
using Microsoft.AspNetCore.Components;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Vehicle;
using Gleanvolt.Providers.Contracts.Vehicle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Gleanvolt.Web.Tests;

namespace Gleanvolt.Web.Screenshots;

/// <summary>
/// The plugins' own pages, rendered by bUnit as the plugins render them and wrapped in their stylesheet: what
/// Gleanvolt's Settings and Car pages show in their frames, for the manual.
/// </summary>
internal static class ProviderPageScreenshot
{
    /// <summary>
    /// A car plugin's own page (#410, #474): the car layer's shared page, as the Volkswagen plugin in gleanvolt-cars
    /// shows it, with a reading the car took nine minutes ago, read just now, and a sign-in section of the plugin's own. The plugin itself is
    /// not in this repository, so its section is drawn here in its shape.
    /// </summary>
    public static string CarPlugin(DateTimeOffset now)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"gleanvolt-screenshot-car-{Guid.NewGuid():N}");

        try
        {
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;

            var time = new FixedTimeProvider(now, TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"));
            var car = new PictureCar(time, new VehicleReading(
                now.AddMinutes(-9),
                SocPercent: 64,
                RangeMetres: 268_000,
                ChargeTimeRemaining: TimeSpan.Zero,
                ChargeState: CarChargeState.Idle,
                PlugState: CarPlugState.Connected));
            car.ReadAsync(null, CancellationToken.None).GetAwaiter().GetResult();

            var options = Options.Create(new ProviderOptions { ProviderId = "volkswagen", Name = "Volkswagen" });
            var connection = new VehicleProviderConnection(options, car, NullLogger<VehicleProviderConnection>.Instance);

            context.Services.AddSingleton(new Gleanvolt.Plugins.PluginInfo("volkswagen", "Volkswagen", "Volkswagen", 8095));
            context.Services.AddSingleton<PluginCar>(car);
            context.Services.AddSingleton(new CarPoller(connection, car, time, NullLogger<CarPoller>.Instance));
            context.Services.AddSingleton(connection);
            // Accepted on Settings → Plugins, as an owner pairs it.
            var credentials = new ProviderCredentials(options, new ProviderSecretStore(directory));
            credentials.Save(new Uri("http://192.168.2.7:8090"), "gvp_picture");
            context.Services.AddSingleton(credentials);
            context.Services.AddSingleton<TimeProvider>(time);

            var markup = context.Render<CarFrame>(parameters => parameters
                .Add(frame => frame.Settings, (RenderFragment)(builder => builder.AddMarkupContent(0, SignInSection)))).Markup;

            // Not connected in a picture: show the car Gleanvolt would have welcomed it with.
            markup = Regex.Replace(
                markup,
                "<p class=\"muted\" id=\"not-connected\">[^<]*</p>",
                $"<dl id=\"car\"><dt>{CarText.GleanvoltCar.En}</dt><dd>Rosie (Volkswagen ID.4)</dd></dl><p id=\"session\" class=\"muted\">{CarText.SessionClosed.En}</p>");

            // The frame is shorter than the page: scrolled, as the owner would, to the plugin's sign-in, which is what the manual's step is about.
            var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Gleanvolt.Plugins.Hosting", "wwwroot", "app.css"));
            return $"""
                <!DOCTYPE html>
                <html lang="en" data-theme="light">
                <head><meta charset="utf-8" /><style>{css}</style></head>
                <body onload="document.getElementById('signin-state').scrollIntoView()">{markup}</body>
                </html>
                """;
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    // The Volkswagen plugin's sign-in and account sections, in their shape and English words, signed in.
    private const string SignInSection = """
        <section>
            <h2>Sign in to volkswagen.de</h2>
            <p class="muted">A cold sign-in always makes Volkswagen email a one-time code. Once you have entered it, this browser is remembered, so a restart of the plugin should not need another.</p>
            <p id="signin-state" class="ok">Signed in. This browser is remembered, so a restart should not need another code.</p>
            <div class="actions">
                <button type="button" id="signin">Sign in</button>
                <button type="button" id="forget" class="secondary">Forget the session</button>
            </div>
            <p class="muted">A signed-in session is saved. Kept as files in /data, readable only by the plugin's user (0600).</p>
        </section>
        <section>
            <h2>The account</h2>
            <label for="username">VW ID (email)</label>
            <input id="username" type="email" value="owner@example.com" />
            <label for="password">Password</label>
            <input id="password" type="password" placeholder="Saved. Leave empty to keep it." />
            <label for="vin">VIN</label>
            <input id="vin" value="WVGZZZE2ZPE000001" />
            <div class="actions"><button type="button" id="account-save" class="secondary">Save the account</button></div>
        </section>
        """;

    // A car that has just been read, for the picture.
    private sealed class PictureCar(TimeProvider time, VehicleReading reading) : PluginCar(new CarPollOptions(), time)
    {
        protected override Task<VehicleReading?> FetchAsync(VehicleInfo? car, CancellationToken cancellationToken) =>
            Task.FromResult<VehicleReading?>(reading);
    }

    /// <summary>
    /// The OpenWeather plugin's own page (#424), as the feed layer's frame shows it: a key saved on the page, the
    /// site from Gleanvolt, and a reading taken a few minutes ago. The plugin itself is in gleanvolt-feeds, so its
    /// page is drawn here in its shape and English words.
    /// </summary>
    public static string OpenWeather(DateTimeOffset now)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
        string Local(DateTimeOffset at, string format) =>
            TimeZoneInfo.ConvertTime(at, zone).ToString(format, System.Globalization.CultureInfo.InvariantCulture);

        var markup = $"""
            <h1>OpenWeather</h1>
            <p id="status" class="ok">Publishing to Gleanvolt.</p>
            <section>
                <h2>Gleanvolt</h2>
                <dl>
                    <dt>Last sent</dt>
                    <dd id="last-published">{Local(now.AddMinutes(-14), "yyyy-MM-dd HH:mm:ss")}</dd>
                </dl>
                <p class="muted" id="token-source">Connected with the token from pairing.</p>
            </section>
            <section>
                <h2>The site</h2>
                <p class="muted">Gleanvolt tells the plugin where the site is when it connects.</p>
                <dl>
                    <dt>Location</dt>
                    <dd id="site">50.0755, 14.4378</dd>
                </dl>
            </section>
            <section>
                <h2>The last reading</h2>
                <dl id="reading">
                    <dt>Conditions</dt>
                    <dd id="reading-condition">few clouds</dd>
                    <dt>Temperature</dt>
                    <dd id="reading-temperature">23.4 °C</dd>
                    <dt>Cloud cover</dt>
                    <dd id="reading-clouds">20 %</dd>
                    <dt>Humidity</dt>
                    <dd>46 %</dd>
                    <dt>Pressure</dt>
                    <dd>1016 hPa</dd>
                    <dt>Visibility</dt>
                    <dd>10 km</dd>
                    <dt>Sunrise – sunset</dt>
                    <dd>04:51 – 21:10</dd>
                    <dt>Observed by OpenWeatherMap</dt>
                    <dd id="reading-observed">{Local(now.AddMinutes(-14), "yyyy-MM-dd HH:mm")}</dd>
                    <dt>Asked</dt>
                    <dd>{Local(now.AddMinutes(-14), "yyyy-MM-dd HH:mm")}</dd>
                </dl>
            </section>
            <section>
                <h2>The OpenWeatherMap key</h2>
                <p class="muted">The weather comes from a free OpenWeatherMap account: create a key under API keys on openweathermap.org. Saving checks the key with one call; the free plan allows a thousand a day.</p>
                <label for="api-key">API key</label>
                <input id="api-key" type="password" autocomplete="new-password" spellcheck="false" placeholder="Saved. Leave empty to keep it." />
                <p class="muted" id="key-source">Saved here. Kept as a file only the plugin's user can read (0600), not encrypted.</p>
                <div class="actions">
                    <button type="button" id="key-save" disabled>Save and check</button>
                    <button type="button" id="key-remove" class="secondary">Remove</button>
                </div>
            </section>
            """;

        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Gleanvolt.Plugins.Hosting", "wwwroot", "app.css"));
        return $"""
            <!DOCTYPE html>
            <html lang="en" data-theme="light">
            <head><meta charset="utf-8" /><style>{css}</style></head>
            <body>{markup}</body>
            </html>
            """;
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Gleanvolt.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Gleanvolt.slnx not found above " + AppContext.BaseDirectory);
    }
}
