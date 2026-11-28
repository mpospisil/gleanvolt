using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Gleanvolt.Web.Components;
using Gleanvolt.Web.Auth;

namespace Gleanvolt.Web;

/// <summary>
/// Registers and maps the parts of the self-hosted UI that are the same regardless of host: cookie
/// authentication, the <see cref="WebOptions.RequireAuthentication"/> toggle, Razor component
/// routing, and the login/logout endpoints.
///
/// <para>Kestrel's listen address, <c>UseStaticWebAssets</c> and the "nothing is listening" fallback
/// are host concerns particular to how Gleanvolt.Worker runs and stay in its <c>Program.cs</c>; this is
/// everything else, factored out so it is exercised the same way in a test host as it is in
/// production, without booting the worker's Modbus clients, session store or MQTT worker.</para>
/// </summary>
public static class WebUiHost
{
    /// <summary>
    /// Fails fast on the one authentication setting that cannot be honoured: a login explicitly
    /// demanded with no password to check against. Nobody could sign in, so every page would be
    /// permanently unreachable — a stopped host says that immediately, where a running one would
    /// look like a broken UI.
    ///
    /// <para>Leaving <c>Web:RequireAuthentication</c> unset is not this case: it means "follow the
    /// password", and no password simply means no login. Call before <c>Build()</c> — same place in
    /// the pipeline as the timezone fail-fast in Program.cs.</para>
    /// </summary>
    public static void ValidateAuthenticationConfig(this WebOptions web)
    {
        if (web.Enabled && web.RequireAuthentication == true && string.IsNullOrWhiteSpace(web.PasswordHash))
        {
            throw new InvalidOperationException(
                "Web:RequireAuthentication is true but Web:PasswordHash is not set, so nobody could "
                + "ever sign in. Generate a hash with 'dotnet Gleanvolt.Worker.dll hash-password "
                + "<password>' and set it via Web__PasswordHash (never in appsettings.json), or "
                + "leave Web:RequireAuthentication unset to run the UI without a login.");
        }
    }

    /// <summary>Registers the UI's services. Only meaningful when <see cref="WebOptions.Enabled"/> is true.</summary>
    public static void AddGleanvoltWebUi(this IServiceCollection services, WebOptions web)
    {
        // Interactive server rendering: the components run here, beside the services they read, and
        // the browser holds a thin circuit. That is what lets a page update itself as each poll
        // lands without a REST API in between -- WebAssembly would need one, and this project needs
        // it for nothing else.
        services.AddRazorComponents().AddInteractiveServerComponents();

        // The viewer's language (#290): which ones are offered depends on the environment, since the
        // pseudo-locale is a development tool.
        services.AddOptions<RequestLocalizationOptions>().Configure<IHostEnvironment>(WebUiCultures.Configure);

        // A null object for a host with no feeds registered, so a page that asks the car can still be
        // constructed where nothing can answer. TryAdd, so Gleanvolt.Hosting's real one wins whenever
        // it has been registered.
        services.TryAddSingleton<IVehicleStateRefresh, NoVehicleRefresh>();
        services.TryAddSingleton<IRetiredCarFeed, NoRetiredCarFeed>();
        services.TryAddSingleton<ITariffSchedule, NoTariffSchedule>();
        services.TryAddSingleton<IExternalProviders, NoExternalProviders>();

        // The one feed (#212): the remembered car plugin, if there is one. Gleanvolt.Hosting registers it;
        // a host that has not gets whatever update service is registered, or none.
        services.TryAddSingleton(provider => new ConfiguredVehicleFeed(provider.GetService<IVehicleUpdateService>()));

        // The Settings panel of each tariff strategy that has settings (#265). A new strategy registers
        // its panel the same way, beside its ITariffProvider; one without a panel has nothing to set.
        services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.Table, typeof(TariffTablePanel)));
        services.AddSingleton(new TariffPanelRegistration(TariffProviderIds.External, typeof(ExternalTariffPanel)));

        // The scheme is registered whenever the UI is enabled, whether or not RequireAuthentication
        // is on: the login and logout endpoints need it to exist either way, and it is DefaultPolicy
        // below -- not this registration -- that decides whether [Authorize] actually turns anyone
        // away.
        services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/login";
                options.Cookie.Name = "solax_auth";
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.SlidingExpiration = true;

                // A cookie issued under another password is refused (#301): a reset or a change signs
                // everybody out, which is the point of resetting a password somebody else may know.
                // A cookie from before stamps existed has none, and is refused the same way -- once.
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = async context =>
                    {
                        var password = context.HttpContext.RequestServices.GetRequiredService<WebPasswordState>();

                        if (!PasswordStampRevalidation.Matches(context.Principal, password))
                        {
                            context.RejectPrincipal();
                            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        }
                    },
                };
            });

        // The same check for a page that is already open: an interactive circuit keeps the identity it
        // was opened with, and without this a tab left open would outlive the reset that was meant to
        // close it.
        services.AddScoped<AuthenticationStateProvider, PasswordStampRevalidation>();

        // Flows the signed-in user down to AuthorizeView and AuthorizeRouteView in both the static
        // and the interactive parts of the component tree -- MainLayout's sign-out control and every
        // page's [Authorize] attribute both depend on this being registered.
        services.AddCascadingAuthenticationState();

        // The hash actually in force, seeded from configuration. An operator who already set
        // Web__PasswordHash never sees a setup page; everyone else gets one until they do.
        services.TryAddSingleton(new WebPasswordState(web.PasswordHash, web.RecoveryKeyHash));

        // Every way the password changes (#301). The code file defaults to the data directory a test
        // host would use; Gleanvolt.Hosting registers the real one, beside the secrets.
        services.TryAddSingleton(new PasswordResetOptions(Path.Combine("data", "password-reset-code.txt")));
        services.TryAddSingleton<WebPasswordService>();

        // No setup mode unless the host has one (#301).
        services.TryAddSingleton<ISetupState, NoSetupState>();

        // Refuses by default, so a host that wires no persistence says so rather than losing a
        // password on the next restart. Gleanvolt.Hosting registers the real one.
        services.TryAddSingleton<IWebPasswordStore, NoWebPasswordStore>();

        services.AddAuthorization(options =>
        {
            // [Authorize] with no policy name resolves to DefaultPolicy. It now asks for a signed-in
            // user unless authentication was explicitly switched off -- note the difference from
            // AuthenticationRequired, which is false merely because no password has been configured
            // *yet*. That case is the setup gate's, not this policy's: the gate holds the UI on the
            // setup page until a password exists, and once one does this policy is already the strict
            // one, with no restart needed to make it so.
            //
            // The login and setup pages carry [AllowAnonymous], which wins regardless.
            options.DefaultPolicy = web.RequireAuthentication == false
                ? new AuthorizationPolicyBuilder().RequireAssertion(_ => true).Build()
                : new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

            // Separate from DefaultPolicy on purpose: "is somebody actually signed in" has to stay
            // accurate for the sign-out control even when RequireAuthentication is off and
            // DefaultPolicy therefore admits anyone.
            options.AddPolicy("Authenticated", policy => policy.RequireAuthenticatedUser());
        });
    }

    /// <summary>
    /// Maps the UI's middleware and endpoints. Only meaningful when <see cref="WebOptions.Enabled"/>
    /// is true. Deliberately does not call <c>MapStaticAssets()</c> -- that reads a manifest generated
    /// for the *host* project (Gleanvolt.Worker), so it stays a host concern in Program.cs, next to the
    /// matching <c>UseStaticWebAssets()</c> call. A test host with no such manifest can still map
    /// everything else here.
    /// </summary>
    public static void MapGleanvoltWebUi(this WebApplication app, WebOptions web)
    {
        // First, so the setup page and the sign-in page are in the viewer's language too.
        app.UseWebUiCultures();

        // Before authentication, deliberately: with no password set there is nothing to authenticate
        // against, so the login page would be a dead end and the gate has to answer first.
        app.UseGleanvoltSetupGate(web);

        app.UseAuthentication();
        app.UseAuthorization();

        // Antiforgery is a hard requirement of MapRazorComponents, not an optional hardening step.
        app.UseAntiforgery();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

        // A plain endpoint rather than a Blazor component: MainLayout's sign-out form has to work
        // from both the interactive and the static pages it's rendered on (see MainLayout.razor),
        // which a normal HTML form post gives for free and a component event handler would not.
        app.MapWebUiCultures();

        app.MapPost("/logout", async context =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            context.Response.Redirect("/login");
        });

        // Said out loud on every start, not only when someone opted out: an open control surface is
        // exactly the sort of thing an operator should be able to establish from a log file after
        // the fact, and the default being open is what makes that worth logging rather than assuming.
        if (web.RequireAuthentication == false)
        {
            // Only reachable by asking for it. Worth a warning every start, because the thing being
            // opted out of is "anyone who can reach this port can drive the charger".
            app.Logger.LogWarning(
                "Web UI authentication is switched off by Web__RequireAuthentication=false: every page "
                + "is reachable by anyone who can reach the port, including the controls that drive the "
                + "charger. Only do this on a network where that is acceptable.");
        }
        else if (!web.AuthenticationRequired)
        {
            app.Logger.LogInformation(
                "Web UI has no password yet, so it is serving only the setup page at {Path}. "
                + "Open it to choose one; nothing else is reachable until you do.",
                SetupGate.Path);
        }
    }
}
