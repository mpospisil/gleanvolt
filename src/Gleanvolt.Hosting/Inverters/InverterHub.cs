using Gleanvolt.Core.Configuration;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Configuration;
using Gleanvolt.Hosting.Tariff.External;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Gleanvolt.Providers.Server;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// The inverter's hub: a plugin publishes readings of the inverter, describes its device and answers each command,
/// and <see cref="ExternalInverterLink"/> hands all of it to whoever waits for it. Nothing here waits.
///
/// <para>On only with <see cref="ExternalInverterOptions.UsePlugin"/>, while the built-in drivers remain.</para>
/// </summary>
public sealed class InverterHub(
    ExternalProviderRegistry registry,
    ProviderHostInfo host,
    ExternalInverterLink link,
    TimeProvider time,
    IOptions<BatteryHoldOptions>? batteryHold = null)
    : ProviderHub<IInverterClient, InverterWelcome>(registry, host), IInverterHub
{
    /// <summary>The kind, as registered.</summary>
    public static ProviderKind Kind { get; } = new(
        InverterContract.Kind,
        "Inverter",
        InverterContract.Major,
        InverterContract.Minor,
        InverterContract.HubPath,
        services => services.GetService<IOptions<ExternalInverterOptions>>()?.Value.UsePlugin == true)
    {
        // A plugin writes to a device: a second one started by mistake must not take it over.
        RemembersProvider = true,
    };

    protected override InverterWelcome CreateWelcome() => new()
    {
        // For the plugin's page only: each command says its own. The hold's switch, the one fixed at start; grid export's
        // dry run changes at runtime and travels in each export command.
        DryRun = batteryHold?.Value is not { Enabled: true, DryRun: false },
        TimeZone = TariffHub.IanaId(time.LocalTimeZone),
    };

    /// <summary>The hello must say what the inverter can do and what it is.</summary>
    protected override (string? Code, string? Reason, IReadOnlyList<Phrase?>? Phrases) Admit(ProviderHello hello) =>
        hello.Inverter is { Features: not null, Device: not null }
            ? (null, null, null)
            : (RefusalCodes.Invalid, "The hello needs the inverter part: what the inverter can do and what it is.",
                [Phrase.Of("Inverter.HelloMissing")]);

    protected override void OnAttached(ProviderHello hello) => link.Attached(hello.ProviderId, hello.Inverter!);

    public Task<PublishResult> Publish(InverterReading reading)
    {
        RequireAttached();

        if (reading is null)
        {
            var empty = new ConfigurationProblems("The reading is empty.", Phrase.Of("Inverter.Empty"));
            Sessions.DataRefused(null, empty, empty.Phrases);
            return Task.FromResult(PublishResult.Refused([.. empty]));
        }

        var problems = InverterReadingValidator.Check(reading, time.GetUtcNow());

        if (problems.Count > 0)
        {
            Sessions.DataRefused(reading.InReplyTo, problems, problems.Phrases);
            link.Refused(reading.InReplyTo, problems);
            return Task.FromResult(PublishResult.Refused([.. problems]));
        }

        link.Accepted(reading);
        Sessions.DataAccepted(reading.InReplyTo);
        return Task.FromResult(PublishResult.Ok);
    }

    public Task Describe(InverterDevice device)
    {
        RequireAttached();

        if (device is not null)
        {
            link.Described(Sessions.Status.ProviderId, device);
        }

        return Task.CompletedTask;
    }

    public Task HoldDone(InverterHoldResult result)
    {
        RequireAttached();

        if (result is not null)
        {
            link.CommandDone(result.InReplyTo, result, result.Error);
        }

        return Task.CompletedTask;
    }

    public Task ExportDone(InverterExportResult result)
    {
        RequireAttached();

        if (result is not null)
        {
            link.CommandDone(result.InReplyTo, result, result.Error);
        }

        return Task.CompletedTask;
    }
}
