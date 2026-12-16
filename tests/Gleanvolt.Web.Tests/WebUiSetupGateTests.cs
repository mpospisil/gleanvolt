using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Auth;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The UI must not serve household telemetry, or the controls that drive the charger, to an
/// unauthenticated network client by default.
///
/// <para>Before this, the default was an open control surface: the UI is on, it binds every
/// interface, and a login was required only if somebody had already configured a password. The
/// warning in the startup log was accurate and protected nobody. These tests pin the replacement —
/// with no password, the only thing served is the page that sets one.</para>
/// </summary>
public sealed class WebUiSetupGateTests : IAsyncDisposable
{
    private WebApplication? _app;

    private async Task<HttpClient> StartAsync(WebOptions web, IWebPasswordStore? store = null, ISetupState? setup = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton(Options.Create(web));
        builder.Services.AddSingleton(new WebBuildInfo("test"));
        builder.Services.AddSingleton(new ChargeControlStatusHolder());
        builder.Services.AddSingleton(TimeProvider.System);
        var mode = new FakeChargeControlModeSelector();
        builder.Services.AddSingleton<IChargeControlModeSelector>(mode);
        builder.Services.AddSingleton<IChargeActions>(new FakeChargeActions(mode));
        builder.Services.AddSingleton<IBatteryHoldSelector>(new FakeBatteryHoldSelector());
        builder.Services.AddSingleton<IForecastRuntimeSettings>(new FakeForecastRuntimeSettings());
        builder.Services.AddSingleton<IServiceShutdown>(new FakeServiceShutdown());
        builder.Services.AddSingleton<ISecretStore>(new FakeSecretStore());
        builder.Services.AddSingleton<IVehicleTelemetry>(new VehicleStateHolder());
        builder.Services.AddSingleton<ISolarForecastService>(new FakeSolarForecastService());
        builder.Services.AddSingleton(EvInfo.Unknown);
        builder.Services.AddSingleton<IFastChargeSelector>(new FakeFastChargeSelector());
        builder.Services.AddSingleton(Sites.Home);
        builder.Services.AddSingleton(new VehicleDisplayOptions(TimeSpan.FromHours(12)));

        if (store is not null)
        {
            builder.Services.AddSingleton(store);
        }

        if (setup is not null)
        {
            builder.Services.AddSingleton(setup);
        }

        builder.Services.AddSingleton(new PasswordResetOptions(Path.Combine(Path.GetTempPath(), $"gleanvolt-gate-{Guid.NewGuid():N}.txt")));

        builder.Services.AddGleanvoltWebUi(web);

        _app = builder.Build();
        _app.MapGleanvoltWebUi(web);

        await _app.StartAsync();

        // TestServer's handler does not follow redirects, which is what these assertions need: the
        // redirect *is* the behaviour under test. A real HttpClientHandler would try the network.
        return _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static WebOptions Unconfigured() => new() { Enabled = true };

    [Fact]
    public async Task With_no_password_the_dashboard_is_not_served_at_all()
    {
        using var client = await StartAsync(Unconfigured());

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(SetupGate.Path, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task With_no_password_the_setup_page_itself_answers()
    {
        using var client = await StartAsync(Unconfigured());

        var response = await client.GetAsync(SetupGate.Path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Set a password", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_set_in_this_process_lifts_the_gate_without_a_restart()
    {
        using var client = await StartAsync(Unconfigured(), new AcceptingPasswordStore());

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).Headers is not null
            ? (await client.GetAsync("/")).StatusCode
            : HttpStatusCode.OK);

        // What the setup page does once it has persisted the hash.
        _app!.Services.GetRequiredService<WebPasswordState>().Set(WebPasswordHasher.Hash("s3cret-enough"));

        var after = await client.GetAsync("/");

        // No longer the setup page: the strict authorization policy takes over and asks for a sign-in.
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains("/login", after.Headers.Location?.OriginalString ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_configured_password_never_shows_a_setup_page()
    {
        using var client = await StartAsync(new WebOptions
        {
            Enabled = true,
            PasswordHash = WebPasswordHasher.Hash("already-configured"),
        });

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login", response.Headers.Location?.OriginalString ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Authentication_can_still_be_switched_off_on_purpose()
    {
        // The deliberate opt-out, for a network where an open UI is acceptable. It has to keep
        // working: the point of this change is that the *default* is closed, not that the choice is
        // taken away.
        using var client = await StartAsync(new WebOptions { Enabled = true, RequireAuthentication = false });

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_api_is_not_redirected_into_the_setup_page()
    {
        // It carries its own key check and answers a program. A 307 to HTML would be a confusing
        // answer to a JSON client.
        using var client = await StartAsync(Unconfigured());

        var response = await client.GetAsync("/api/v1/health");

        Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public void A_host_that_cannot_persist_refuses_rather_than_pretending()
    {
        // A password that appeared to save and vanished on the next restart would reopen the UI with
        // nobody told, which is the failure this whole feature exists to prevent.
        Assert.False(new NoWebPasswordStore().Save(WebPasswordHasher.Hash("anything-at-all")));
    }

    private sealed class AcceptingPasswordStore : IWebPasswordStore
    {
        public bool Save(string passwordHash) => true;
    }

    private static WebOptions WithPassword() => new()
    {
        Enabled = true,
        PasswordHash = WebPasswordHasher.Hash("s3cret-enough"),
    };

    [Fact]
    public async Task In_setup_mode_a_page_that_needs_the_controller_goes_to_settings()
    {
        using var client = await StartAsync(WithPassword(), setup: new SetupModeState());

        var dashboard = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
        Assert.Equal(SetupGate.SetupModePath, dashboard.Headers.Location!.OriginalString);

        // Settings itself is let through -- to the sign-in, not round in a loop.
        var settings = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Redirect, settings.StatusCode);
        Assert.Contains("/login", settings.Headers.Location!.ToString());

        // And every tab of it, under the addresses of the 2026-11-27 reorganization.
        foreach (var tab in new[] { "/settings/forecast-prices", "/settings/integrations", "/settings/system" })
        {
            var response = await client.GetAsync(tab);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/login", response.Headers.Location!.ToString());
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/login")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/forgot-password")).StatusCode);
    }

    [Fact]
    public async Task In_setup_mode_the_wizard_itself_is_let_through_to_the_sign_in()
    {
        using var client = await StartAsync(WithPassword(), setup: new SetupModeState());

        var wizard = await client.GetAsync("/wizard/devices");

        Assert.Equal(HttpStatusCode.Redirect, wizard.StatusCode);
        Assert.Contains("/login", wizard.Headers.Location!.ToString());
    }

    [Fact]
    public async Task In_setup_mode_with_a_password_the_provider_endpoints_are_not_redirected()
    {
        // #576: a plugin pairs and collects its token while the owner is still in the wizard. The
        // password gate let /providers through, the setup-mode gate did not, so once the password
        // was set every knock and collect poll got a 302 to /wizard and an Accept never arrived.
        using var client = await StartAsync(WithPassword(), setup: new SetupModeState());

        // The paths of Gleanvolt.Providers.Contracts' PairingPaths and Charger.HubPath, which this
        // project does not reference. The endpoints live in Gleanvolt.Api, so here they answer 404:
        // what matters is that the gate let them through.
        foreach (var path in new[] { "/providers/pairing", "/providers/pairing/abc/collect", "/providers/charger/negotiate" })
        {
            using var body = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            var response = await client.PostAsync(path, body);
            Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
        }
    }

    [Fact]
    public async Task In_setup_mode_with_no_password_the_first_stop_is_the_password()
    {
        using var client = await StartAsync(Unconfigured(), setup: new SetupModeState());

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(SetupGate.Path, response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Setting_the_first_password_shows_the_recovery_key_once()
    {
        using var client = await StartAsync(Unconfigured(), new AcceptingPasswordStore());

        var page = await client.GetAsync("/setup");
        var body = await page.Content.ReadAsStringAsync();
        var antiforgery = page.Headers.GetValues("Set-Cookie").First(c => c.Contains("Antiforgery", StringComparison.Ordinal)).Split(';')[0];
        var token = System.Text.RegularExpressions.Regex.Match(body, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/setup")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "setup",
                ["__RequestVerificationToken"] = token,
                ["Input.Password"] = "s3cret-enough",
                ["Input.Confirm"] = "s3cret-enough",
            }),
        };
        request.Headers.Add("Cookie", antiforgery);

        var answer = await (await client.SendAsync(request)).Content.ReadAsStringAsync();

        Assert.Matches("id=\"recovery-key\">([A-Z0-9]{5}-){4}[A-Z0-9]{5}<", answer);
        Assert.True(_app!.Services.GetRequiredService<WebPasswordState>().IsSet);

        // Once: the next visit is the already-set-up page, with no key on it.
        var again = await client.GetStringAsync("/setup");
        Assert.DoesNotContain("recovery-key\"", again, StringComparison.Ordinal);
    }

    private sealed class SetupModeState : ISetupState
    {
        private static readonly SetupStatus Missing = new(
            [new SetupProblem(SetupArea.Inverter, "No inverter is configured. Set Pv:Inverter:Host.", null)], []);

        public bool SetupMode => true;

        public SetupStatus AtStartup => Missing;

        public SetupStatus Current() => Missing;
    }
}
