using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Inverter;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gleanvolt.Providers.Testing;

/// <summary>
/// An inverter hub on a loopback port, for an inverter plugin's tests. It speaks the inverter contract as
/// Gleanvolt does: the plugin connects with the ordinary SDK, says hello, and is then read and commanded through
/// <see cref="ReadAsync"/>, <see cref="SetBatteryHoldAsync"/> and <see cref="SetExportAsync"/>. Every reading is
/// checked by <see cref="InverterReadingRules"/>, and one that breaks them is refused, as Gleanvolt refuses it.
/// </summary>
/// <remarks>
/// It sends no refresh on its own: a test gets Gleanvolt's silence, for the failsafe, by not calling
/// <see cref="ReadAsync"/>. One plugin at a time, as in Gleanvolt.
/// </remarks>
public sealed class InverterTestHub : IAsyncDisposable
{
    /// <summary>The largest message the hub takes, as Gleanvolt: 1 MiB.</summary>
    public const long MaximumMessageBytes = TestHubs.MaximumMessageBytes;

    private readonly InverterTestHubOptions _options;
    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<InverterReading>> _reads = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<object>> _commands = new(StringComparer.Ordinal);
    private readonly List<InverterDevice> _descriptions = [];
    private readonly Lock _gate = new();
    private readonly List<InverterReading> _readings = [];
    private readonly List<RefusedInverterReading> _refusals = [];
    private readonly List<ProviderStatus> _statuses = [];
    private readonly PairingDesk _pairing;
    private TaskCompletionSource<ProviderHello> _hello = NewHello();
    private string? _connectionId;
    private ProviderHello? _attached;
    private string? _remembered;
    private (string Code, string Reason)? _lastRefusal;

    private InverterTestHub(InverterTestHubOptions options, WebApplication app, Uri endpoint, string token)
    {
        _options = options;
        _app = app;
        Endpoint = endpoint;
        Token = token;
        _pairing = new PairingDesk(token);
    }

    /// <summary>Where the plugin connects: <c>http://127.0.0.1:&lt;port&gt;</c>, without the hub's path.</summary>
    public Uri Endpoint { get; }

    /// <summary>The token the plugin connects with.</summary>
    public string Token { get; }

    /// <summary>The hello of the plugin connected now, or null.</summary>
    public ProviderHello? Hello
    {
        get
        {
            lock (_gate)
            {
                return _attached;
            }
        }
    }

    /// <summary>Whether a plugin is connected and its hello was accepted.</summary>
    public bool IsAttached => Hello is not null;

    /// <summary>What the connected plugin said its inverter can do, or null with none connected.</summary>
    public InverterFeatures? Features => Hello?.Inverter?.Features;

    /// <summary>Every device the plugin described, in its hellos and with <c>Describe</c>, oldest first.</summary>
    public IReadOnlyList<InverterDevice> Descriptions => Snapshot(_descriptions);

    /// <summary>
    /// The plugin id the hub remembers : the first that was accepted. Another id is refused with
    /// <see cref="RefusalCodes.AnotherProvider"/>, connected or not, until <see cref="Forget"/>.
    /// </summary>
    public string? RememberedProviderId
    {
        get
        {
            lock (_gate)
            {
                return _remembered;
            }
        }
    }

    /// <summary>The code and reason of the last hello the hub refused, or null.</summary>
    public (string Code, string Reason)? LastRefusal
    {
        get
        {
            lock (_gate)
            {
                return _lastRefusal;
            }
        }
    }

    /// <summary>Forgets the remembered plugin, as the owner's Forget on Gleanvolt's Settings: the next to say hello is remembered.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _remembered = null;
        }
    }

    /// <summary>The newest status the plugin reported, or null.</summary>
    public ProviderStatus? Status
    {
        get
        {
            lock (_gate)
            {
                return _statuses.Count == 0 ? null : _statuses[^1];
            }
        }
    }

    /// <summary>Every status the plugin reported, oldest first.</summary>
    public IReadOnlyList<ProviderStatus> Statuses => Snapshot(_statuses);

    /// <summary>Every pairing knock the hub accepted, oldest first.</summary>
    public IReadOnlyList<PairingKnock> PairingKnocks => _pairing.Knocks;

    /// <summary>Every reading the hub accepted, asked for or not, oldest first.</summary>
    public IReadOnlyList<InverterReading> Readings => Snapshot(_readings);

    /// <summary>Every reading the hub refused, with why, oldest first.</summary>
    public IReadOnlyList<RefusedInverterReading> Refusals => Snapshot(_refusals);

    /// <summary>Starts a hub on a free loopback port.</summary>
    public static async Task<InverterTestHub> StartAsync(InverterTestHubOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new InverterTestHubOptions();
        var token = TestHubs.Token(options.Token);
        var builder = TestHubs.CreateBuilder();

        // The instance is made before the app is built, so the hub can be handed it; the app and the address are
        // filled in once it runs.
        var holder = new Holder();
        builder.Services.AddSingleton(holder);

        var app = builder.Build();
        TestHubs.UseToken(app, token);
        app.MapHub<TestInverterHub>(InverterContract.HubPath);
        if (options.AcceptPairing)
        {
            TestHubs.MapPairing(app, () => holder.Hub!._pairing);
        }

        await app.StartAsync(cancellationToken).ConfigureAwait(false);

        var hub = new InverterTestHub(options, app, TestHubs.Address(app), token);
        holder.Hub = hub;
        return hub;
    }

    /// <summary>Points the plugin's SDK at this hub: its <see cref="Endpoint"/> and <see cref="Token"/>.</summary>
    public void Configure(ProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Endpoint = Endpoint;
        options.Token = Token;
    }

    /// <summary>Waits until a plugin has said hello and been accepted, and returns its hello.</summary>
    public Task<ProviderHello> WaitForHelloAsync(CancellationToken cancellationToken = default)
    {
        Task<ProviderHello> hello;
        lock (_gate)
        {
            hello = _hello.Task;
        }

        return WaitAsync(hello, "the plugin to say hello", cancellationToken);
    }

    /// <summary>Waits until the plugin reports a status that <paramref name="match"/> accepts (any, when null).</summary>
    public async Task<ProviderStatus> WaitForStatusAsync(Func<ProviderStatus, bool>? match = null, CancellationToken cancellationToken = default)
    {
        match ??= _ => true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Timeout);

        try
        {
            while (true)
            {
                if (Statuses.LastOrDefault(match) is { } status)
                {
                    return status;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The plugin reported no such status within {_options.Timeout.TotalSeconds:0} s.");
        }
    }

    /// <summary>
    /// Reads the inverter as Gleanvolt does on every poll: sends <c>RefreshRequested</c> and waits for the
    /// <c>Publish</c> that quotes it. Throws <see cref="InverterContractException"/> when the reading breaks the
    /// contract's rules, and <see cref="TimeoutException"/> when none comes.
    /// </summary>
    public async Task<InverterReading> ReadAsync(CancellationToken cancellationToken = default)
    {
        var id = RequestId.New();
        var answer = Pending(_reads, id);

        try
        {
            await Client().RefreshRequested(new RefreshRequest(id, _options.Time.GetUtcNow())).ConfigureAwait(false);
            return await WaitAsync(answer.Task, "a reading", cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _reads.TryRemove(id.Value, out _);
        }
    }

    /// <summary>Sends <c>SetBatteryHold</c> and waits for its <c>HoldDone</c>.</summary>
    public async Task<InverterHoldResult> SetBatteryHoldAsync(
        bool hold, double targetWatts = 0, bool dryRun = false, string reason = "test", CancellationToken cancellationToken = default) =>
        (InverterHoldResult)await CommandAsync(
            id => Client().SetBatteryHold(new InverterHoldCommand(id, hold, targetWatts, dryRun, reason)), cancellationToken).ConfigureAwait(false);

    /// <summary>Sends <c>SetExport</c> and waits for its <c>ExportDone</c>.</summary>
    public async Task<InverterExportResult> SetExportAsync(
        InverterExportTarget target, int? maximumWatts = null, bool dryRun = false, string reason = "test", CancellationToken cancellationToken = default) =>
        (InverterExportResult)await CommandAsync(
            id => Client().SetExport(new InverterExportCommand(id, target, maximumWatts, dryRun, reason)), cancellationToken).ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    // ---- What the hub calls ----

    internal InverterWelcome Welcome(ProviderHello hello, string connectionId)
    {
        var welcome = new InverterWelcome
        {
            HostVersion = "test",
            ContractMajor = InverterContract.Major,
            ContractMinor = InverterContract.Minor,
            DryRun = _options.DryRun,
            TimeZone = _options.TimeZone,
        };

        var (code, reason) = HelloRules.CheckInverter(hello);

        lock (_gate)
        {
            if (code is null && _remembered is { } remembered && remembered != hello.ProviderId)
            {
                (code, reason) = (RefusalCodes.AnotherProvider,
                    $"Gleanvolt reads the inverter through the plugin {remembered}. The owner presses Forget on Settings to let another in.");
            }

            if (code is null && _attached is { } current && _connectionId != connectionId && current.ProviderId != hello.ProviderId)
            {
                (code, reason) = (RefusalCodes.AnotherProvider, $"Another inverter provider, {current.Name}, is connected.");
            }

            if (code is not null)
            {
                _lastRefusal = (code, reason!);
                return welcome with { Accepted = false, ReasonCode = code, Reason = reason };
            }

            _connectionId = connectionId;
            _attached = hello;
            _remembered ??= hello.ProviderId;
            _descriptions.Add(hello.Inverter!.Device);
            _hello.TrySetResult(hello);
        }

        return welcome with { Accepted = true };
    }

    internal void Detached(string connectionId)
    {
        lock (_gate)
        {
            if (_connectionId != connectionId)
            {
                return;
            }

            _connectionId = null;
            _attached = null;
            _hello = NewHello();
        }
    }

    internal bool IsCurrent(string connectionId)
    {
        lock (_gate)
        {
            return _connectionId == connectionId;
        }
    }

    internal void Reported(ProviderStatus status)
    {
        lock (_gate)
        {
            _statuses.Add(status);
        }
    }

    internal PublishResult Published(InverterReading? reading)
    {
        if (reading is null)
        {
            return PublishResult.Refused(["The reading is empty."]);
        }

        var problems = InverterReadingRules.Check(reading, _options.Time.GetUtcNow());
        TaskCompletionSource<InverterReading>? waiting = null;
        if (reading.InReplyTo is { } id)
        {
            _reads.TryGetValue(id.Value, out waiting);
        }

        lock (_gate)
        {
            if (problems.Count > 0)
            {
                _refusals.Add(new RefusedInverterReading(reading, problems));
            }
            else
            {
                _readings.Add(reading);
            }
        }

        if (problems.Count > 0)
        {
            waiting?.TrySetException(new InverterContractException("Gleanvolt would refuse the reading.", problems));
            return PublishResult.Refused(problems);
        }

        waiting?.TrySetResult(reading);
        return PublishResult.Ok;
    }

    internal void Described(InverterDevice? device)
    {
        if (device is null)
        {
            return;
        }

        lock (_gate)
        {
            _descriptions.Add(device);
        }
    }

    internal void CommandDone(RequestId? inReplyTo, object result)
    {
        if (inReplyTo is { } id && _commands.TryGetValue(id.Value, out var waiting))
        {
            waiting.TrySetResult(result);
        }
    }

    // ---- Inside ----

    private async Task<object> CommandAsync(Func<RequestId, Task> send, CancellationToken cancellationToken)
    {
        var id = RequestId.New();
        var answer = Pending(_commands, id);

        try
        {
            await send(id).ConfigureAwait(false);
            return await WaitAsync(answer.Task, "the command's answer", cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _commands.TryRemove(id.Value, out _);
        }
    }

    private IInverterClient Client()
    {
        string? connectionId;
        lock (_gate)
        {
            connectionId = _connectionId;
        }

        if (connectionId is null)
        {
            throw new InvalidOperationException("No inverter plugin is connected. Wait for it with WaitForHelloAsync first.");
        }

        return _app.Services.GetRequiredService<IHubContext<TestInverterHub, IInverterClient>>().Clients.Client(connectionId);
    }

    private async Task<T> WaitAsync<T>(Task<T> task, string what, CancellationToken cancellationToken)
    {
        try
        {
            return await task.WaitAsync(_options.Timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Waited {_options.Timeout.TotalSeconds:0} s for {what}.");
        }
    }

    private static TaskCompletionSource<T> Pending<T>(ConcurrentDictionary<string, TaskCompletionSource<T>> pending, RequestId id)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id.Value] = answer;
        return answer;
    }

    private IReadOnlyList<T> Snapshot<T>(List<T> list)
    {
        lock (_gate)
        {
            return [.. list];
        }
    }

    private static TaskCompletionSource<ProviderHello> NewHello() => new(TaskCreationOptions.RunContinuationsAsynchronously);


    internal sealed class Holder
    {
        public InverterTestHub? Hub { get; set; }
    }
}
