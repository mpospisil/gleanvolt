using System.Collections.Concurrent;
using System.Text.Json;
using Gleanvolt.Devices;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Gleanvolt.Providers.Server;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using InverterReading = Gleanvolt.Providers.Contracts.Inverter.InverterReading;

namespace Gleanvolt.Hosting.Inverters;

/// <summary>
/// Gleanvolt's side of an inverter plugin: what <see cref="ExternalInverterDriver"/> asks, and what
/// <see cref="InverterHub"/> answers. A read sends <see cref="IInverterClient.RefreshRequested"/> through
/// <c>IHubContext</c> and waits for a publish quoting it; a command is sent the same way and waits for its answer.
/// The hub itself never waits. Every failure throws: nothing here guesses.
///
/// <para>The device the plugin last described is kept on disk, so the REST API's <c>/site</c> knows the inverter
/// from the start, before the plugin has reconnected.</para>
/// </summary>
public sealed class ExternalInverterLink : Gleanvolt.Core.Interfaces.IDescribedInverter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly IServiceProvider _services;
    private readonly ExternalInverterOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<ExternalInverterLink> _logger;
    private readonly string _descriptionPath;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<InverterReading>> _reads = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<object>> _commands = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private volatile Held? _held;
    private InverterDevice? _device;

    public ExternalInverterLink(
        IServiceProvider services,
        IOptions<ExternalInverterOptions> options,
        TimeProvider time,
        ILogger<ExternalInverterLink> logger,
        IHostEnvironment? environment = null)
    {
        _services = services;
        _options = options.Value;
        _time = time;
        _logger = logger;
        _descriptionPath = Path.GetFullPath(Path.IsPathRooted(_options.DescriptionPath)
            ? _options.DescriptionPath
            : Path.Combine(environment?.ContentRootPath ?? AppContext.BaseDirectory, _options.DescriptionPath));
        _device = LoadDescription();
    }

    /// <summary>The newest accepted reading, or null. Stale as soon as a command is sent.</summary>
    public InverterReading? Current => _held?.Reading;

    /// <summary>What the attached, or last, plugin said its inverter can do, or null before any said hello since the start.</summary>
    public InverterFeatures? Features { get; private set; }

    /// <summary>The device the plugin last described, kept across restarts; null before any plugin has.</summary>
    public InverterDevice? Device
    {
        get
        {
            lock (_gate)
            {
                return _device;
            }
        }
    }

    /// <inheritdoc />
    Gleanvolt.Core.Models.DescribedInverterDevice? Gleanvolt.Core.Interfaces.IDescribedInverter.Current => Device is { } device
        ? new(device.Driver, device.Model, device.Name, device.Host, device.Port, device.UnitId)
        : null;

    /// <summary>Whether an inverter plugin is attached right now.</summary>
    public bool IsAttached => Sessions?.ConnectionId is not null;

    /// <summary>The attached plugin's name, or null.</summary>
    public string? ProviderName => Sessions?.Status.ProviderName;

    // Resolved here rather than injected: the registry is built from the kinds.
    private ProviderSessions? Sessions => _services.GetRequiredService<ExternalProviderRegistry>().For(InverterContract.Kind);

    /// <summary>
    /// A reading of the inverter: the held one if it arrived within <see cref="ExternalInverterOptions.ReadingMaxAge"/>
    /// and no command was sent since, otherwise a fresh one asked for. Throws <see cref="InverterNotConnectedException"/>
    /// when no plugin is attached, <see cref="TimeoutException"/> when it doesn't answer in time, and
    /// <see cref="InvalidOperationException"/> when its answer was refused.
    /// </summary>
    public async Task<InverterReading> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (_held is { Stale: false } held && _time.GetUtcNow() - held.ReceivedAt <= _options.ReadingMaxAge)
        {
            return held.Reading;
        }

        var timeout = _options.ReadTimeout;
        var request = Sessions?.BeginRequest(timeout)
            ?? throw new InverterNotConnectedException("No inverter plugin is connected to Gleanvolt.");
        var answer = new TaskCompletionSource<InverterReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        _reads[request.Id.Value] = answer;

        try
        {
            await Client(request.ConnectionId)
                .RefreshRequested(new RefreshRequest(request.Id, _time.GetUtcNow()))
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            return await answer.Task.WaitAsync(timeout, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The inverter plugin did not answer a read within {timeout.TotalSeconds:0.#} s.");
        }
        finally
        {
            _reads.TryRemove(request.Id.Value, out _);
        }
    }

    /// <summary>Holds or releases the battery through the plugin; the hold's state after it, error included.</summary>
    public async Task<InverterHoldResult> SetBatteryHoldAsync(
        bool hold, double targetWatts, bool dryRun, string reason, CancellationToken cancellationToken = default) =>
        (InverterHoldResult)await CommandAsync(
            (client, id) => client.SetBatteryHold(new InverterHoldCommand(id, hold, targetWatts, dryRun, reason)),
            hold ? "hold the battery" : "release the battery",
            cancellationToken).ConfigureAwait(false);

    /// <summary>Switches export through the plugin; export's state after it, error included.</summary>
    public async Task<InverterExportResult> SetExportAsync(
        InverterExportTarget target, int? maximumWatts, bool dryRun, string reason, CancellationToken cancellationToken = default) =>
        (InverterExportResult)await CommandAsync(
            (client, id) => client.SetExport(new InverterExportCommand(id, target, maximumWatts, dryRun, reason)),
            $"switch export ({target})",
            cancellationToken).ConfigureAwait(false);

    private async Task<object> CommandAsync(Func<IInverterClient, RequestId, Task> send, string what, CancellationToken cancellationToken)
    {
        var connection = Sessions?.ConnectionId
            ?? throw new InverterNotConnectedException($"Could not {what}: no inverter plugin is connected to Gleanvolt.");

        // Whatever happens next, the held reading no longer says what the inverter does.
        if (_held is { } held)
        {
            _held = held with { Stale = true };
        }

        var id = RequestId.New();
        var answer = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        _commands[id.Value] = answer;
        var timeout = _options.CommandTimeout;

        try
        {
            await send(Client(connection), id).WaitAsync(cancellationToken).ConfigureAwait(false);
            return await answer.Task.WaitAsync(timeout, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The inverter plugin did not say whether it could {what} within {timeout.TotalSeconds:0.#} s.");
        }
        finally
        {
            _commands.TryRemove(id.Value, out _);
        }
    }

    /// <summary>The hub accepted a plugin's hello.</summary>
    internal void Attached(string providerId, InverterHello hello)
    {
        Features = hello.Features;
        Described(providerId, hello.Device);
    }

    /// <summary>The plugin described its device: kept, and written down for the next start.</summary>
    internal void Described(string? providerId, InverterDevice device)
    {
        lock (_gate)
        {
            if (_device == device)
            {
                return;
            }

            _device = device;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_descriptionPath)!);
            File.WriteAllText(_descriptionPath, JsonSerializer.Serialize(new Description(providerId, device), Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Could not keep the inverter's description at {Path} ({Reason}).", _descriptionPath, ex.Message);
        }
    }

    /// <summary>The hub accepted <paramref name="reading"/>; a read waiting on its request has its answer.</summary>
    internal void Accepted(InverterReading reading)
    {
        _held = new Held(reading, _time.GetUtcNow(), Stale: false);

        if (reading.InReplyTo is { } id && _reads.TryGetValue(id.Value, out var answer))
        {
            answer.TrySetResult(reading);
        }
    }

    /// <summary>The hub refused a reading; a read waiting on <paramref name="inReplyTo"/> fails with the problems.</summary>
    internal void Refused(RequestId? inReplyTo, IReadOnlyList<string> problems)
    {
        if (inReplyTo is not null && _reads.TryGetValue(inReplyTo.Value, out var answer))
        {
            answer.TrySetException(new InvalidOperationException(
                "Gleanvolt refused the inverter plugin's reading: " + string.Join(" ", problems)));
        }
    }

    /// <summary>The plugin answered a command. One nobody waits for any more is logged and dropped.</summary>
    internal void CommandDone(RequestId? inReplyTo, object result, string? error)
    {
        if (inReplyTo is { } id && _commands.TryGetValue(id.Value, out var answer))
        {
            answer.TrySetResult(result);
        }
        else
        {
            _logger.LogInformation("The inverter plugin answered a command Gleanvolt no longer waits for ({Outcome}).", error ?? "done");
        }
    }

    private InverterDevice? LoadDescription()
    {
        try
        {
            return File.Exists(_descriptionPath)
                ? JsonSerializer.Deserialize<Description>(File.ReadAllText(_descriptionPath), Json)?.Device
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("Could not read the inverter's description at {Path} ({Reason}).", _descriptionPath, ex.Message);
            return null;
        }
    }

    private IInverterClient Client(string connectionId) =>
        _services.GetRequiredService<IHubContext<InverterHub, IInverterClient>>().Clients.Client(connectionId);

    private sealed record Held(InverterReading Reading, DateTimeOffset ReceivedAt, bool Stale);

    private sealed record Description(string? ProviderId, InverterDevice Device);
}
