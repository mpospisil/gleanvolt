using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Providers.Client.Inverter;

/// <summary>
/// What an inverter plugin's author writes: read the inverter, carry out the battery hold and export commands, and
/// end what it holds when Gleanvolt goes quiet.
/// </summary>
public interface IInverterSource
{
    /// <summary>What the inverter can do. Sent in every hello.</summary>
    InverterFeatures Features { get; }

    /// <summary>The inverter as the plugin's page has it. Sent in every hello, and again when <see cref="DeviceChanged"/> is raised.</summary>
    InverterDevice Device { get; }

    /// <summary>Raise it when the owner changed the device on the plugin's page: the SDK describes it to Gleanvolt again.</summary>
    event Action? DeviceChanged;

    /// <summary>The inverter now. Throw when it can't be read: Gleanvolt's read then times out. <see cref="InverterReading.InReplyTo"/> is filled in by the SDK.</summary>
    Task<InverterReading> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Hold or release the battery, or say what would have been in dry run. Throw, or return an error, when it can't.</summary>
    Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken);

    /// <summary>Switch export, or say what would have been in dry run. Throw, or return an error, when it can't.</summary>
    Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// The failsafe: no refresh has come from Gleanvolt for <see cref="InverterProviderOptions.QuietAfter"/>, connected
    /// or not. End whatever the plugin holds on the inverter that wouldn't end on its own. Called once per silence, and
    /// again every 30 s while it throws; after it succeeds, again only once refreshes have come back and stopped. Do the
    /// same when the plugin stops.
    /// </summary>
    Task GleanvoltWentQuietAsync(CancellationToken cancellationToken);
}

/// <summary>The inverter kind's own options.</summary>
public sealed class InverterProviderOptions
{
    /// <summary>How long without a refresh from Gleanvolt before <see cref="IInverterSource.GleanvoltWentQuietAsync"/>. Default 2 minutes.</summary>
    public TimeSpan QuietAfter { get; set; } = TimeSpan.FromMinutes(2);
}

/// <summary>
/// The inverter kind's connection: publishes once after every accepted hello, answers every
/// <see cref="IInverterClient.RefreshRequested"/> with a reading, carries out every command and answers it, describes
/// the device again when the source says it changed, and calls the failsafe when Gleanvolt goes quiet. Reads and
/// commands go to the inverter one at a time, in the order they came.
/// </summary>
public sealed class InverterProviderConnection : ProviderConnection<InverterWelcome>
{
    /// <summary>How soon a failsafe that failed is tried again.</summary>
    internal static readonly TimeSpan FailsafeRetry = TimeSpan.FromSeconds(30);

    private readonly IInverterSource _source;
    private readonly TimeSpan _quietAfter;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _device = new(1, 1);
    private readonly Lock _gate = new();
    private ITimer? _quiet;
    private bool _wentQuiet;
    private volatile bool _stopping;
    private InverterDevice? _described;

    public InverterProviderConnection(
        IOptions<ProviderOptions> options, IInverterSource source, ILogger<InverterProviderConnection> logger,
        IOptions<InverterProviderOptions>? inverter = null, TimeProvider? time = null, ProviderCredentials? credentials = null)
        : base(options.Value, InverterContract.HubPath, InverterContract.Major, InverterContract.Minor, logger, credentials)
    {
        _source = source;
        _quietAfter = inverter?.Value.QuietAfter ?? TimeSpan.FromMinutes(2);
        _time = time ?? TimeProvider.System;
        _source.DeviceChanged += OnDeviceChanged;
    }

    /// <summary>Reads the inverter and publishes, unprompted. Null when no session is attached or the read failed.</summary>
    public Task<PublishResult?> PublishNowAsync(CancellationToken cancellationToken = default) => PublishAsync(null, cancellationToken);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Counted from the start, connected or not: a plugin that never reaches Gleanvolt holds nothing for it either.
        lock (_gate)
        {
            _quiet ??= _time.CreateTimer(_ => _ = Task.Run(WentQuietAsync), null, _quietAfter, Timeout.InfiniteTimeSpan);
        }

        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// Stops: the session closes, the command or read in hand finishes, and none runs after it. Whatever the plugin
    /// does to the inverter as it stops comes after this, with nothing from Gleanvolt to undo it.
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _stopping = true;
            _quiet?.Dispose();
            _quiet = null;
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        // Waits for the one in hand; any queued behind it sees _stopping and leaves the inverter alone.
        await _device.WaitAsync(cancellationToken).ConfigureAwait(false);
        _device.Release();
    }

    public override void Dispose()
    {
        _source.DeviceChanged -= OnDeviceChanged;
        _quiet?.Dispose();
        base.Dispose();
    }

    protected override void OnConfigure(HubConnection connection)
    {
        // Each answered from a task of its own: the receive loop is not held while the inverter answers.
        connection.On<RefreshRequest>(ProviderMethods.RefreshRequested, request =>
        {
            Heard();
            _ = Task.Run(() => PublishAsync(request.Id, CancellationToken.None));
            return Task.CompletedTask;
        });

        connection.On<InverterHoldCommand>(ProviderMethods.SetBatteryHold, command =>
        {
            _ = Task.Run(() => CommandAsync(
                ProviderMethods.HoldDone,
                $"{(command.Hold ? "hold" : "release")} the battery{(command.DryRun ? " (dry run)" : string.Empty)} ({command.Reason})",
                token => _source.SetBatteryHoldAsync(command, token),
                error => new InverterHoldResult(command.Id, error, Held: false, null, null, Wrote: false),
                result => result.Error,
                result => result.Wrote));
            return Task.CompletedTask;
        });

        connection.On<InverterExportCommand>(ProviderMethods.SetExport, command =>
        {
            _ = Task.Run(() => CommandAsync(
                ProviderMethods.ExportDone,
                $"export {command.Target}{(command.DryRun ? " (dry run)" : string.Empty)} ({command.Reason})",
                token => _source.SetExportAsync(command, token),
                error => new InverterExportResult(command.Id, ExportOn: null, Wrote: false, InverterAtZero: false, error),
                result => result.Error,
                result => result.Wrote));
            return Task.CompletedTask;
        });
    }

    protected override ProviderHello OnHello(ProviderHello hello)
    {
        var device = _source.Device;
        lock (_gate)
        {
            _described = device;
        }

        return hello with { Inverter = new InverterHello(_source.Features, device) };
    }

    protected override async Task OnWelcomedAsync(InverterWelcome welcome, CancellationToken cancellationToken)
    {
        // A change between the hello and the welcome found the plugin not yet attached: described now, so Gleanvolt
        // doesn't keep the hello's device.
        await DescribeAsync().ConfigureAwait(false);
        await PublishAsync(null, cancellationToken).ConfigureAwait(false);
    }

    // A refresh: Gleanvolt is there. Restarts the count, and lets a later silence call the failsafe again.
    private void Heard()
    {
        lock (_gate)
        {
            _wentQuiet = false;
            _quiet?.Change(_quietAfter, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task WentQuietAsync()
    {
        lock (_gate)
        {
            if (_wentQuiet || _quiet is null)
            {
                return;
            }

            _wentQuiet = true;
        }

        Logger.LogWarning("No word from Gleanvolt for {Minutes:0.#} min: ending what the plugin holds on the inverter.", _quietAfter.TotalMinutes);
        await _device.WaitAsync().ConfigureAwait(false);

        try
        {
            if (_stopping)
            {
                return;
            }

            await _source.GleanvoltWentQuietAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // What it holds may still be on the inverter: tried again until it goes, or Gleanvolt is heard from.
            Logger.LogError(ex, "The inverter's failsafe failed; trying again in {Seconds:0} s.", FailsafeRetry.TotalSeconds);
            lock (_gate)
            {
                if (!_stopping && _quiet is not null)
                {
                    _wentQuiet = false;
                    _quiet.Change(FailsafeRetry, Timeout.InfiniteTimeSpan);
                }
            }
        }
        finally
        {
            _device.Release();
        }
    }

    private void OnDeviceChanged() => _ = Task.Run(DescribeAsync);

    // Describes the source's device when it differs from the one Gleanvolt last heard of. Not attached, nothing is sent:
    // the next hello carries the device, and the welcome describes any change made while it was answered.
    private async Task DescribeAsync()
    {
        if (!IsAttached)
        {
            return;
        }

        var device = _source.Device;
        lock (_gate)
        {
            if (device == _described)
            {
                return;
            }

            _described = device;
        }

        try
        {
            await Connection.InvokeAsync(ProviderMethods.Describe, device).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Could not describe the inverter to Gleanvolt ({Reason}).", ex.Message);
            lock (_gate)
            {
                // Tried again at the next change or welcome.
                if (_described == device)
                {
                    _described = null;
                }
            }
        }
    }

    private async Task CommandAsync<TResult>(
        string answer, string what, Func<CancellationToken, Task<TResult>> run, Func<string, TResult> failed, Func<TResult, string?> errorOf,
        Func<TResult, bool> wrote)
    {
        TResult result;
        await _device.WaitAsync().ConfigureAwait(false);

        try
        {
            if (_stopping)
            {
                Logger.LogInformation("Inverter: did not {What}: the plugin is stopping.", what);
                result = failed("The plugin is stopping.");
                return;
            }

            result = await run(CancellationToken.None).ConfigureAwait(false);
            if (errorOf(result) is { } error)
            {
                Logger.LogWarning("Inverter: could not {What}: {Reason}", what, error);
            }
            else if (wrote(result))
            {
                Logger.LogInformation("Inverter: {What}.", what);
            }
            else
            {
                // Gleanvolt repeats a command every poll (a release while nothing is held): one that changed nothing
                // would otherwise put a line in the plugin's log every few seconds.
                Logger.LogDebug("Inverter: {What}.", what);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Inverter: could not {What}: {Reason}", what, ex.Message);
            result = failed(ex.Message);
        }
        finally
        {
            _device.Release();
        }

        try
        {
            if (IsAttached)
            {
                await Connection.InvokeAsync(answer, result).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Could not tell Gleanvolt how a command ended ({Reason}).", ex.Message);
        }
    }

    private async Task<PublishResult?> PublishAsync(RequestId? inReplyTo, CancellationToken cancellationToken)
    {
        if (!IsAttached)
        {
            return null;
        }

        InverterReading reading;
        await _device.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_stopping)
            {
                return null;
            }

            reading = await _source.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No answer at all: Gleanvolt's read times out, which is the truth.
            Logger.LogWarning("Could not read the inverter ({Reason}).", ex.Message);
            return null;
        }
        finally
        {
            _device.Release();
        }

        try
        {
            var result = await Connection.InvokeAsync<PublishResult>(
                ProviderMethods.Publish, reading with { InReplyTo = inReplyTo }, cancellationToken).ConfigureAwait(false);

            if (!result.Accepted)
            {
                Logger.LogWarning("Gleanvolt refused the inverter's reading: {Problems}", string.Join(" ", result.Problems));
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning("Could not publish the inverter's reading ({Reason}).", ex.Message);
            return null;
        }
    }
}

/// <summary>Registration.</summary>
public static class InverterProviderServiceCollectionExtensions
{
    /// <summary>
    /// Runs an inverter plugin in this host: <typeparamref name="TSource"/> reads and commands the inverter, and the
    /// connection to Gleanvolt runs as a hosted service. A <see cref="TimeProvider"/> registered in the host times the
    /// failsafe.
    /// </summary>
    public static IServiceCollection AddGleanvoltInverterProvider<TSource>(
        this IServiceCollection services, Action<ProviderOptions> configure, Action<InverterProviderOptions>? inverter = null)
        where TSource : class, IInverterSource
    {
        services.Configure(configure);
        services.Configure(inverter ?? (_ => { }));
        services.Configure<ProviderPageOptions>(options => options.Kind ??= InverterContract.Kind);
        services.TryAddSingleton<ProviderCredentials>();
        services.AddSingleton<IInverterSource, TSource>();
        services.AddSingleton(provider => new InverterProviderConnection(
            provider.GetRequiredService<IOptions<ProviderOptions>>(),
            provider.GetRequiredService<IInverterSource>(),
            provider.GetRequiredService<ILogger<InverterProviderConnection>>(),
            provider.GetRequiredService<IOptions<InverterProviderOptions>>(),
            provider.GetService<TimeProvider>(),
            provider.GetService<ProviderCredentials>()));
        services.AddHostedService(provider => provider.GetRequiredService<InverterProviderConnection>());
        services.AddGleanvoltPairing(provider => provider.GetRequiredService<InverterProviderConnection>().HubPath);
        return services;
    }
}
