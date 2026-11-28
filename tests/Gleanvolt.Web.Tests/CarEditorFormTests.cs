using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Web.Auth;
using Gleanvolt.Web.Components;

namespace Gleanvolt.Web.Tests;

/// <summary>
/// The form that configures the car on the Car settings tab (issue #214). What it has to get right: the
/// car's own fields are editable with no feed choice at all, what is saved but not yet running is said, and
/// the retired-feed notice is not its business.
/// </summary>
public class CarEditorFormTests : BunitContext
{
    private readonly FakeEvEditor _editor = new();
    private readonly FakeServiceShutdown _shutdown = new();
    private readonly FakeRetiredCarFeed _retired = new();

    public CarEditorFormTests()
    {
        Services.AddSingleton<IEvEditor>(_editor);
        Services.AddSingleton<IRetiredCarFeed>(_retired);
        Services.AddSingleton<IServiceShutdown>(_shutdown);

        // A login, which is what makes the form editable at all.
        Services.AddSingleton(Options.Create(new WebOptions { PasswordHash = "hash" }));
        Services.AddSingleton(new WebPasswordState("hash"));

        // The restart asks the browser to watch for the controller coming back; the script is not here.
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static string Field(string key) => "#car-" + key.Replace(':', '-');

    private IRenderedComponent<CarEditorForm> Form() => Render<CarEditorForm>();

    // -- No feed choice (the feed is the plugin the owner runs; it has its own section).

    [Fact]
    public void TheFormHasNoFeedChoice()
    {
        var form = Form();

        Assert.Empty(form.FindAll("#car-feed"));
        Assert.Empty(form.FindAll("#car-feed-note"));
    }

    [Fact]
    public void The_retired_notice_is_not_on_the_form() // it moved to CarFeedSection
    {
        _retired.Moved(CarFeedPlugin.VwGroup);

        Assert.Empty(Form().FindAll("#car-feed-retired"));
    }

    [Fact]
    public void TheSaveNoteIsInATip()
    {
        var form = Form();
        var tip = form.FindComponent<InfoTip>();

        Assert.Contains("overrides", tip.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            form.FindAll("#car-editor > p"),
            paragraph => paragraph.TextContent.Contains("overrides", StringComparison.OrdinalIgnoreCase));
    }

    // -- The car's own fields.

    [Fact]
    public void The_cars_fields_are_editable_with_no_feed_at_all()
    {
        // Phases, the currents and the pack are what make charging correct, and none of them depends
        // on anything reading the car.
        var form = Form();

        form.Find(Field(EvSettingKeys.Phases)).Change("1");
        form.Find("#car-save").Click();

        Assert.Equal("1", Assert.Single(_editor.Saves)[EvSettingKeys.Phases]);
    }

    [Fact]
    public void Phases_is_a_choice_rather_than_free_text()
    {
        // The one that goes wrong quietly: a single-phase car behind a three-phase wallbox has every
        // power figure overstated threefold.
        var form = Form();

        var options = form.Find(Field(EvSettingKeys.Phases)).QuerySelectorAll("option")
            .Select(option => option.GetAttribute("value"));

        Assert.Equal(["", "1", "2", "3"], options);
    }

    [Fact]
    public void The_installations_band_is_shown_beside_the_currents() =>
        Assert.Contains("6–16 A", Form().Find("#car-editor").TextContent);

    [Fact]
    public void Saves_only_what_changed()
    {
        var form = Form();

        form.Find(Field(EvSettingKeys.Model)).Input("ID.4 GTX");
        form.Find("#car-save").Click();

        var saved = Assert.Single(_editor.Saves);
        Assert.Equal(new Dictionary<string, string> { [EvSettingKeys.Model] = "ID.4 GTX" }, saved);
    }

    [Fact]
    public void Says_where_each_value_comes_from_and_reverts_what_this_page_set()
    {
        _editor.Stored[EvSettingKeys.Phases] = "1";

        var form = Form();
        var phases = form.Find(Field(EvSettingKeys.Phases)).ParentElement!;

        Assert.Contains("web UI", phases.QuerySelector(".source")!.TextContent);
        Assert.Contains("Revert to 3", phases.QuerySelector(".revert")!.TextContent);

        form.Find(".revert").Click();

        Assert.Equal([EvSettingKeys.Phases], _editor.Reverts);
        Assert.Equal("3", form.Find(Field(EvSettingKeys.Phases)).GetAttribute("value"));
    }

    // -- Saved, not applied.

    [Fact]
    public void Lists_what_is_saved_but_not_running_with_the_restart_beside_it()
    {
        _editor.Stored[EvSettingKeys.Phases] = "1";

        var form = Form();
        var pending = form.Find("#car-pending");

        Assert.Contains("Saved, not applied", pending.TextContent);
        Assert.Contains("3 → 1", pending.TextContent);

        form.Find("#restart").Click();
        form.Find("#restart-confirm").Click();

        Assert.Equal(["Web UI"], _shutdown.Restarts);
    }

    [Fact]
    public void Nothing_pending_means_no_banner() => Assert.Empty(Form().FindAll("#car-pending"));

    // -- Refusals and the read-only rule.

    [Fact]
    public void Shows_the_refusal_and_keeps_what_was_typed()
    {
        _editor.Refuse = ["Ev:Vehicles:0:Phases (4) must be 1, 2 or 3."];
        var form = Form();

        form.Find(Field(EvSettingKeys.MinChargingCurrentAmps)).Input("8");
        form.Find("#car-save").Click();

        Assert.Contains("must be 1, 2 or 3", form.Find("#car-problems").TextContent);
        Assert.Empty(_editor.Stored);
        Assert.Equal("8", form.Find(Field(EvSettingKeys.MinChargingCurrentAmps)).GetAttribute("value"));
    }

    [Fact]
    public void Without_a_login_the_form_is_read_only()
    {
        // Without a login anyone on the LAN could change what reads the car.
        Services.AddSingleton(Options.Create(new WebOptions()));
        Services.AddSingleton(new WebPasswordState(null));
        var form = Render<CarEditorForm>();

        Assert.Contains("no login", form.Find("#car-readonly").TextContent);
        Assert.All(form.FindAll("input, select"), control => Assert.True(control.HasAttribute("disabled")));
        Assert.Empty(form.FindAll("#car-save"));
    }

    [Fact]
    public void A_password_set_after_startup_makes_the_form_editable_without_a_restart()
    {
        // Issue #254: /setup records the hash in WebPasswordState, never in the startup WebOptions.
        Services.AddSingleton(Options.Create(new WebOptions()));
        var password = new WebPasswordState(null);
        Services.AddSingleton(password);
        password.Set("hash");

        var form = Form();

        Assert.Empty(form.FindAll("#car-readonly"));
        Assert.NotNull(form.Find("#car-save"));
    }

    [Fact]
    public void A_host_that_cannot_apply_edits_says_so_and_takes_none()
    {
        _editor.Unavailable = "This host does not read a web UI overrides file.";

        var form = Form();

        Assert.Contains("does not read", form.Find("#car-unavailable").TextContent);
        Assert.All(form.FindAll("input, select"), control => Assert.True(control.HasAttribute("disabled")));
        Assert.Empty(form.FindAll("#car-save"));
    }

    [Fact]
    public void Every_string_on_the_form_comes_from_a_resource()
    {
        _retired.Moved(CarFeedPlugin.Volkswagen);
        var form = PseudoLocale.Render(() => Form());

        PseudoLocale.AssertTranslated(form.Markup, "Volkswagen");
    }
}
