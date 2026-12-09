using Gleanvolt.Providers.Client.Inverter;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Gleanvolt.Inverters;

/// <summary>
/// The base of an inverter plugin's inverter: what the SDK asks (<see cref="IInverterSource"/>), and the status the
/// page shows and Gleanvolt is told. Report it with <see cref="Healthy"/> after a good read and <see cref="Problem"/>
/// when the inverter can't be read; keep <see cref="LastReading"/> for the page.
/// </summary>
public abstract class PluginInverter : IInverterSource, IPluginStatus
{
    /// <summary>The status, the last reading or the device changed: the page renders again.</summary>
    public event Action? Changed;

    /// <inheritdoc />
    public event Action? DeviceChanged;

    /// <inheritdoc />
    public abstract InverterFeatures Features { get; }

    /// <inheritdoc />
    public abstract InverterDevice Device { get; }

    /// <summary>The last reading, for the page; null before the first.</summary>
    public InverterReading? LastReading { get; protected set; }

    /// <inheritdoc />
    public ProviderStatus? Status { get; private set; }

    /// <summary>The status in both languages, for the page; null when healthy without a warning.</summary>
    public Words? StatusWords { get; private set; }

    /// <inheritdoc />
    public abstract Task<InverterReading> ReadAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<InverterHoldResult> SetBatteryHoldAsync(InverterHoldCommand command, CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<InverterExportResult> SetExportAsync(InverterExportCommand command, CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task GleanvoltWentQuietAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The plugin is stopping: end what it holds on the inverter that wouldn't end on its own, as
    /// <see cref="GleanvoltWentQuietAsync"/> does. Nothing by default.
    /// </summary>
    public virtual Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Read well; a warning the owner should see, if any.</summary>
    protected void Healthy(Words? warning = null)
    {
        if (warning is { } said)
        {
            SetStatus(new ProviderStatus(false, said.En, NeedsOwner: true, Messages: said.All), said);
        }
        else
        {
            SetStatus(new ProviderStatus(true), null);
        }
    }

    /// <summary>Not read: why, a short code, and whether only the owner can fix it.</summary>
    protected void Problem(Words what, string code, bool needsOwner) =>
        SetStatus(new ProviderStatus(false, what.En, NeedsOwner: needsOwner, Code: code, Messages: what.All), what);

    /// <summary>Something the page shows changed.</summary>
    protected void RaiseChanged() => Changed?.Invoke();

    /// <summary>The owner changed the device on the page: Gleanvolt is told the new description.</summary>
    protected void RaiseDeviceChanged()
    {
        DeviceChanged?.Invoke();
        Changed?.Invoke();
    }

    private void SetStatus(ProviderStatus status, Words? words)
    {
        Status = status;
        StatusWords = words;
        Changed?.Invoke();
    }
}

/// <summary>What Gleanvolt said in its welcome, for the page.</summary>
public sealed class GleanvoltSession
{
    /// <summary>The last welcome; null before the first.</summary>
    public InverterWelcome? Welcome { get; internal set; }
}

/// <summary>Tells Gleanvolt the inverter's status after every hello and whenever it changes.</summary>
public sealed class StatusReporter : PluginStatusReporter<InverterWelcome>
{
    public StatusReporter(InverterProviderConnection connection, PluginInverter inverter, GleanvoltSession session, ILogger<StatusReporter> logger)
        : base(connection, inverter, logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(session);

        connection.Welcomed += welcome => session.Welcome = welcome;
    }
}

/// <summary>Calls <see cref="PluginInverter.StopAsync"/> when the plugin stops, so a hold that would not end on its own is ended.</summary>
internal sealed class InverterLifetime(
    InverterProviderConnection connection, PluginInverter inverter, ILogger<InverterLifetime> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // The connection first: it finishes the command in hand and runs none after it, so nothing Gleanvolt sent
        // can hold the battery again once the inverter's stop has released it.
        await connection.StopAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await inverter.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Could not end what the plugin holds on the inverter as it stops ({Reason}).", ex.Message);
        }
    }
}
