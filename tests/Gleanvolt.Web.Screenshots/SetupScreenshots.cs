using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Auth;
using Gleanvolt.Web.Components;
using Gleanvolt.Web.Components.Pages;
using Gleanvolt.Web.Tests;

namespace Gleanvolt.Web.Screenshots;

/// <summary>
/// The manual's "Setting up" pictures (#329): the password page and each step of the setup wizard, Inverter, Site
/// and Finish (#442), on a fresh install whose SolaX inverter plugin has just asked to connect (1.5). The site shows
/// what an owner would have typed, so the reader sees a filled form rather than an empty one.
/// </summary>
public sealed class SetupScreenshots : ScreenshotTest
{
    private readonly FakePvSystemEditor _pv = new();
    private readonly FakeExternalProviders _providers = new();
    private readonly WizardSetup _setup = new();

    public SetupScreenshots()
    {
        // A fresh install: the site as an owner would type it.
        _pv.Running.Clear();
        _pv.Running[PvSystemSettingKeys.Id] = "home-roof";
        _pv.Running[PvSystemSettingKeys.Name] = "Home Roof";
        _pv.Running[PvSystemSettingKeys.AzimuthDegrees] = "180";
        _pv.Running[PvSystemSettingKeys.TiltDegrees] = "35";
        _pv.Running[PvSystemSettingKeys.CapacityKwp] = "9.2";
        _pv.Running[PvSystemSettingKeys.InverterCapacityKw] = "8";
        _pv.Running[PvSystemSettingKeys.Latitude] = "50.0755";
        _pv.Running[PvSystemSettingKeys.Longitude] = "14.4378";
        _pv.Running[PvSystemSettingKeys.TimeZone] = "Europe/Prague";
        _pv.Running[PvSystemSettingKeys.HomeBatteryCapacityKWh] = "11.6";

        Services.AddSingleton<IPvSystemEditor>(_pv);
        Services.AddSingleton<IServiceShutdown>(new FakeServiceShutdown());
        Services.AddSingleton<ISetupState>(_setup);

        // No token yet on a fresh install: the Inverter step and Finish offer to make the one a plugin connects with.
        _providers.Set(new ExternalProviderStatus("inverter", "Inverter", "/providers/inverter", false, ExternalProviderState.Waiting));
        _providers.Set(new ExternalProviderStatus("charger", "Charger", "/providers/charger", false, ExternalProviderState.Waiting));
        Services.AddSingleton<IExternalProviders>(_providers);
        Services.AddSingleton<IEvEditor>(new FakeEvEditor());
        Services.AddSingleton<ISolcastAccountEditor>(new FakeSolcastAccountEditor());
        // The weather source (#424): nothing chosen yet on a new installation.
        Services.AddSingleton<IWeatherSourceSelection>(new FakeWeatherSourceSelection());
        Services.AddSingleton<IIntegrationsEditor>(new FakeIntegrationsEditor());
        Services.AddSingleton<ITariffEditor>(new FakeTariffEditor());
        Services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.Table, typeof(TariffTablePanel)));
        Services.AddSingleton<TimeProvider>(TimeProvider.System);
        Services.AddSingleton(Options.Create(new WebOptions { PasswordHash = "hash" }));
        Services.AddSingleton(new WebPasswordState("hash"));
    }

    [Fact]
    public void The_password_page()
    {
        Services.AddSingleton(new WebPasswordState(null));
        SignedOut();

        Capture(RenderPage<Setup>("/setup"), "setup-password", selector: ".login-card");
    }

    [Fact]
    public void The_recovery_key()
    {
        // The setup page shows the key only in answer to the form's POST, which bUnit does not make;
        // this is that branch of Setup.razor, with the same component and the same card around it.
        SignedOut();
        RenderFragment card = builder =>
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "login-card");
            builder.OpenElement(2, "h1");
            builder.AddContent(3, Resources.SharedText.PasswordSet);
            builder.CloseElement();
            builder.OpenComponent<RecoveryKeyPanel>(4);
            builder.AddAttribute(5, nameof(RecoveryKeyPanel.Key), "K7QD2-M9XRT-4WBHN-P3ZLF-8VCJE");
            builder.AddAttribute(6, nameof(RecoveryKeyPanel.Intro), Resources.SharedText.RecoveryKeyIntro);
            builder.AddAttribute(7, nameof(RecoveryKeyPanel.ContinueHref), "/login");
            builder.AddAttribute(8, nameof(RecoveryKeyPanel.ContinueText), Resources.SharedText.RecoveryKeySaved);
            builder.CloseComponent();
            builder.CloseElement();
        };

        Capture(RenderPage<Fragment>("/setup", new Dictionary<string, object?> { [nameof(Fragment.ChildContent)] = card }), "setup-recovery-key", selector: ".login-card");
    }

    [Fact]
    public void The_inverter_step_with_its_plugin_asking_to_connect()
    {
        _providers.Waiting.Add(new PairingRequestView(
            "r1", "inverter", "solax-inverter", "SolaX inverter", "1.0.0", "192.168.1.5", true, "4821",
            new DateTimeOffset(2026, 6, 14, 10, 0, 0, TimeSpan.FromHours(2)), PairingBlock.None));
        SignedIn();

        Capture(Step("inverter"), "wizard-inverter", selector: Main);
    }

    [Fact]
    public void The_site_step()
    {
        SignedIn();

        Capture(Step("site"), "wizard-site", selector: Main);
    }

    [Fact]
    public void The_finish()
    {
        _setup.Status = new SetupStatus([], [OptionalSetting.Tariff, OptionalSetting.Mqtt, OptionalSetting.Weather]);
        SignedIn();

        Capture(Step("finish"), "wizard-finish", selector: Main);
    }

    // The page without the menu bar: about as wide as the manual's column, so the text stays readable.
    private const string Main = "main.content";

    private IRenderedComponent<LayoutView> Step(string step) =>
        RenderPage<Wizard>("/wizard/" + step, new Dictionary<string, object?> { [nameof(Wizard.Step)] = step });

    /// <summary>Renders its child content, so a fragment can be passed where a page is expected.</summary>
    private sealed class Fragment : ComponentBase
    {
        [Parameter] public RenderFragment? ChildContent { get; set; }

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder) =>
            builder.AddContent(0, ChildContent);
    }

    private sealed class WizardSetup : ISetupState
    {
        public SetupStatus Status { get; set; } = new([], []);

        public bool SetupMode => true;

        public SetupStatus AtStartup => Status;

        public SetupStatus Current() => Status;
    }
}
