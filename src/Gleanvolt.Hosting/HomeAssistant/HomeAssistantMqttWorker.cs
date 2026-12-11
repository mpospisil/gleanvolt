using Gleanvolt.Core.Configuration;
using System.Globalization;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Client;
using Gleanvolt.Core.Enums;
using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Core.Strategies;
using Gleanvolt.Hosting.Configuration;

namespace Gleanvolt.Hosting.HomeAssistant;

/// <summary>
/// Publishes the controller to Home Assistant over MQTT: on connect it sends retained discovery
/// configs (so HA auto-creates the device + entities), marks itself available, and subscribes to every
/// command topic it published; it then republishes status periodically. An incoming press starts or
/// stops charging through <see cref="IChargeActions"/> — the same seam the web UI drives, so the two
/// surfaces cannot disagree. Disabled by default.
/// </summary>
public sealed class HomeAssistantMqttWorker : BackgroundService
{
    private readonly HomeAssistantOptions _options;
    private readonly HaDiscovery _discovery;
    private readonly IChargeActions _actions;
    private readonly IBatteryHoldSelector _batteryHold;
    private readonly IForecastRuntimeSettings _forecastSettings;
    private readonly ITargetedChargeSelector _target;
    private readonly IFastChargeSelector _fast;
    private readonly IVehicleTelemetry? _vehicle;
    private readonly VehicleOptions _vehicleOptions;

    // The car's pack, from the Ev section. Not VehicleOptions: the capacity and efficiency left the
    // feed's section in #124, and a Vehicle:BatteryCapacityKWh that is still set stops the host.
    private readonly VehiclePackLimits _pack;

    // The manufacturer feed whose health the Car feed entity carries (issue #140), or null when none
    // is configured -- in which case the entity is not published and this is never read.
    private readonly ConfiguredVehicleFeed? _vehicleFeed;
    private readonly TargetedChargeOptions _targetedOptions;
    private readonly ISolarGridSettings? _solarGrid;

    // The tariff (issue #265), read on the publish tick like the vehicle feed's health.
    private readonly ITariffSchedule? _tariff;
    private readonly IGridPriceTimelineSource? _prices;

    // The low-tariff-only flags (#274), set by the two switches and published from on every tick.
    private readonly IChargePriceLimitSettings? _priceLimits;

    // Forecasted until full (#279), set by its switch and published from on every tick like the two above.
    private readonly IUntilFullSettings? _untilFull;
    private readonly IServiceShutdown _shutdown;
    private readonly TimeProvider _timeProvider;
    private readonly bool _batteryHoldEnabled;
    private readonly ChargeControlStatusHolder _statusHolder;
    private readonly ILogger<HomeAssistantMqttWorker> _logger;
    private IMqttClient? _client;

    // The half-made request: what the number and the text entities hold until the button applies them.
    // It lives here rather than in the selector because an amount typed and not yet activated is not a
    // request -- the selector only ever holds something the controller is actually working to.
    private double _pendingEnergyWh;
    private DateTimeOffset? _pendingDeparture;
    private string _pendingDepartureText = string.Empty;
    private TargetedChargePriority _pendingPriority = TargetedChargePriority.Cheapest;
    private double _pendingRestSocPercent;
    private bool _pendingSunOnly;
    private ChargePriceLimit? _pendingPriceLimit;
    private decimal? _pendingPriceLimitMax;

    // The same arrangement for the fast charge's amount (#119). Full is the default, so a dashboard
    // nobody has touched presses the button and gets what the button has always done.
    private FastChargeBasis _pendingFastBasis = FastChargeBasis.Full;
    private double _pendingFastEnergyWh;
    private double _pendingFastSocPercent = 80;
    private DateTimeOffset? _pendingFastDeparture;
    private string _pendingFastDepartureText = string.Empty;

    /// <param name="discovery">
    /// The topic layout and the discovery payloads. Resolved rather than constructed here since
    /// issue #143: the configuration page has to show the same topics this publishes on, and one owner
    /// of the layout is the whole reason <see cref="HaDiscovery"/> exists.
    /// </param>
    public HomeAssistantMqttWorker(
        IOptions<HomeAssistantOptions> options,
        IOptions<BatteryHoldOptions> batteryHoldOptions,
        IChargeActions actions,
        IBatteryHoldSelector batteryHold,
        IForecastRuntimeSettings forecastSettings,
        ITargetedChargeSelector target,
        IFastChargeSelector fast,
        IServiceShutdown shutdown,
        ChargeControlStatusHolder statusHolder,
        ILogger<HomeAssistantMqttWorker> logger,
        IOptions<TargetedChargeOptions> targetedOptions,
        IOptions<VehicleOptions> vehicleOptions,
        EvInfo ev,
        HaDiscovery discovery,
        IVehicleTelemetry? vehicle = null,
        ConfiguredVehicleFeed? vehicleFeed = null,
        TimeProvider? timeProvider = null,
        ISolarGridSettings? solarGrid = null,
        ITariffSchedule? tariff = null,
        IChargePriceLimitSettings? priceLimits = null,
        IUntilFullSettings? untilFull = null,
        ITariffEditor? tariffEditor = null,
        IGridPriceTimelineSource? prices = null)
    {
        _tariffEditor = tariffEditor;
        _prices = prices;
        _untilFull = untilFull;
        _solarGrid = solarGrid;
        _tariff = tariff;
        _priceLimits = priceLimits;
        _options = options.Value;
        _batteryHoldEnabled = batteryHoldOptions.Value.Enabled;
        _discovery = discovery;
        _actions = actions;
        _batteryHold = batteryHold;
        _forecastSettings = forecastSettings;
        _target = target;
        _fast = fast;
        _vehicle = vehicle;
        _vehicleFeed = vehicleFeed;
        _vehicleOptions = vehicleOptions.Value;
        _pack = ev.Pack;
        _targetedOptions = targetedOptions.Value;
        _pendingRestSocPercent = _targetedOptions.JustInTime.RestSocPercent;
        _shutdown = shutdown;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _statusHolder = statusHolder;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Home Assistant MQTT integration is disabled.");
            return;
        }

        var factory = new MqttFactory();
        _client = factory.CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += OnMessageReceivedAsync;

        var clientOptionsBuilder = new MqttClientOptionsBuilder()
            .WithTcpServer(_options.BrokerHost, _options.BrokerPort)
            .WithClientId(_discovery.ClientId)
            .WithWillTopic(_discovery.AvailabilityTopic)
            .WithWillPayload(HaDiscovery.PayloadOffline)
            .WithWillRetain();

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            clientOptionsBuilder.WithCredentials(_options.Username, _options.Password);
        }

        var clientOptions = clientOptionsBuilder.Build();

        _logger.LogInformation(
            "Home Assistant MQTT integration enabled; broker {Host}:{Port}.", _options.BrokerHost, _options.BrokerPort);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_client.IsConnected)
                {
                    await _client.ConnectAsync(clientOptions, stoppingToken).ConfigureAwait(false);
                    await OnConnectedAsync(stoppingToken).ConfigureAwait(false);
                }

                await PublishStatusAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Home Assistant MQTT cycle failed; will retry.");
            }

            try
            {
                await Task.Delay(_options.StatusInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await MarkOfflineAndDisconnectAsync().ConfigureAwait(false);
    }

    private async Task OnConnectedAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Connected to MQTT broker; publishing Home Assistant discovery.");

        // Remove any entities from older versions (e.g. the previous on/off switch).
        foreach (var topic in _discovery.RetiredDiscoveryTopics())
        {
            await PublishAsync(topic, string.Empty, retain: true, cancellationToken).ConfigureAwait(false);
        }

        // Retained state left under a prefix this installation no longer publishes on. Nothing reads it
        // once the configs above point elsewhere; clearing it is what keeps the broker readable.
        foreach (var topic in _discovery.RetiredStateTopics())
        {
            await PublishAsync(topic, string.Empty, retain: true, cancellationToken).ConfigureAwait(false);
        }

        foreach (var (topic, payload) in _discovery.DiscoveryMessages())
        {
            await PublishAsync(topic, payload, retain: true, cancellationToken).ConfigureAwait(false);
        }

        await PublishAsync(_discovery.AvailabilityTopic, HaDiscovery.PayloadOnline, retain: true, cancellationToken).ConfigureAwait(false);

        foreach (var (objectId, _, _, _) in HaDiscovery.StartButtons)
        {
            await _client!.SubscribeAsync(_discovery.ButtonCommandTopic(objectId), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await _client!.SubscribeAsync(_discovery.ChargeOffCommandTopic, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (_batteryHoldEnabled)
        {
            await _client.SubscribeAsync(_discovery.BatteryHoldCommandTopic, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        foreach (var objectId in HaDiscovery.NumberObjectIds)
        {
            await _client.SubscribeAsync(_discovery.NumberCommandTopic(objectId), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        foreach (var objectId in HaDiscovery.SelectObjectIds)
        {
            await _client.SubscribeAsync(_discovery.SelectCommandTopic(objectId), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        foreach (var objectId in HaDiscovery.TextObjectIds)
        {
            await _client.SubscribeAsync(_discovery.TextCommandTopic(objectId), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (_priceLimits is not null)
        {
            foreach (var objectId in HaDiscovery.PriceLimitControls.Select(control => control.SwitchId)
                .Concat(HaDiscovery.LowTariffSwitches.Select(alias => alias.ObjectId)))
            {
                await _client.SubscribeAsync(_discovery.SwitchCommandTopic(objectId), cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        if (_untilFull is not null)
        {
            await _client.SubscribeAsync(_discovery.SwitchCommandTopic(HaDiscovery.UntilFullSwitch), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await _client.SubscribeAsync(_discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch), cancellationToken: cancellationToken).ConfigureAwait(false);
        await _client.SubscribeAsync(_discovery.SwitchCommandTopic(HaDiscovery.TargetPriceLimitSwitch), cancellationToken: cancellationToken).ConfigureAwait(false);
        await _client.SubscribeAsync(_discovery.SwitchCommandTopic(HaDiscovery.TargetLowTariffOnlySwitch), cancellationToken: cancellationToken).ConfigureAwait(false);
        await _client.SubscribeAsync(_discovery.ActivateTargetCommandTopic, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _client.SubscribeAsync(_discovery.StopServiceCommandTopic, cancellationToken: cancellationToken).ConfigureAwait(false);

        await PublishStatusAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task PublishStatusAsync(CancellationToken cancellationToken)
    {
        if (_client is null || !_client.IsConnected)
        {
            return;
        }

        var status = _statusHolder.Current;

        if (_batteryHoldEnabled)
        {
            // Report what is actually armed on the inverter (status.BatteryHoldActive), not what was
            // asked for — a write that failed then shows in HA as the switch springing back to OFF.
            // Before the first poll there is no status yet, so fall back to the requested state.
            var held = status?.BatteryHoldActive ?? _batteryHold.Hold;
            await PublishAsync(_discovery.BatteryHoldStateTopic, HaDiscovery.SwitchState(held), retain: true, cancellationToken).ConfigureAwait(false);
        }

        await PublishNumberStatesAsync(cancellationToken).ConfigureAwait(false);
        await PublishPriceLimitStatesAsync(cancellationToken).ConfigureAwait(false);
        await PublishUntilFullStateAsync(cancellationToken).ConfigureAwait(false);
        await PublishSunOnlyStateAsync(cancellationToken).ConfigureAwait(false);
        await PublishTargetPriceLimitStateAsync(cancellationToken).ConfigureAwait(false);
        await PublishTextStatesAsync(cancellationToken).ConfigureAwait(false);
        await PublishSelectStatesAsync(cancellationToken).ConfigureAwait(false);

        if (status is not null)
        {
            // Read on the publish tick rather than pushed on change: Health is a cheap property by
            // contract, and a feed whose state changes between two status intervals has changed
            // nothing an automation could act on any sooner.
            var importPrice = _prices is null ? null : await ImportPriceAsync(status.Timestamp, cancellationToken).ConfigureAwait(false);

            await PublishAsync(
                _discovery.StateTopic,
                StateJsonFor(status, _prices is null ? null : () => importPrice),
                retain: true,
                cancellationToken).ConfigureAwait(false);
        }
    }

    // The state payload for one tick. The feed is read through ConfiguredVehicleFeed each time, so a car plugin
    // remembered or forgotten after start shows here without a restart.
    internal string StateJsonFor(ChargeControlStatus status, Func<decimal?>? importPrice = null) =>
        _discovery.StateJson(status, _vehicleFeed?.Service?.Health, _tariff?.Timeline, importPrice);

    // What a grid kWh costs now, resolved (#544). A store that cannot be read leaves the price unknown, as everywhere.
    private async Task<decimal?> ImportPriceAsync(DateTimeOffset at, CancellationToken cancellationToken)
    {
        try
        {
            return (await _prices!.PriceAtAsync(at, cancellationToken).ConfigureAwait(false))?.ImportFinal;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not resolve the grid price for Home Assistant.");
            return null;
        }
    }

    // The tariff's low import price: what low tariff only means as a limit. Null while the tariff has no prices.
    // The low tariff's price as a limit, or null where it is none (one price, or spot import: ChargePriceLimitRules).
    private decimal? LowPrice => _tariffEditor is { } editor
        ? ChargePriceLimitRules.FromLowTariffOnly(editor.Read())?.MaxPerKwh
        : _tariff?.Timeline?.Prices?.LowPerKwh;

    private readonly ITariffEditor? _tariffEditor;

    // What the controller is using, on every tick, so a limit changed on the web page shows here too: the switches,
    // and the deprecated low-tariff-only aliases, which read on while the limit is on.
    private async Task PublishPriceLimitStatesAsync(CancellationToken cancellationToken)
    {
        if (_priceLimits is null)
        {
            return;
        }

        foreach (var (switchId, _, mode, _) in HaDiscovery.PriceLimitControls)
        {
            await PublishAsync(
                _discovery.SwitchStateTopic(switchId), HaDiscovery.SwitchState(_priceLimits.LimitFor(mode).Enabled), retain: true, cancellationToken).ConfigureAwait(false);
        }

        foreach (var (objectId, mode, _) in HaDiscovery.LowTariffSwitches)
        {
            await PublishAsync(
                _discovery.SwitchStateTopic(objectId), HaDiscovery.SwitchState(_priceLimits.LimitFor(mode).Enabled), retain: true, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PublishUntilFullStateAsync(CancellationToken cancellationToken)
    {
        if (_untilFull is null)
        {
            return;
        }

        await PublishAsync(
            _discovery.SwitchStateTopic(HaDiscovery.UntilFullSwitch),
            HaDiscovery.SwitchState(_untilFull.UntilFull),
            retain: true,
            cancellationToken).ConfigureAwait(false);
    }

    // The running request outranks whatever was last switched, like the priority: a sun-only charge
    // started from the web UI shows up here too.
    private Task PublishSunOnlyStateAsync(CancellationToken cancellationToken)
    {
        var sunOnly = _target.Request is { } request ? request.Constraints?.IsSunOnly == true : _pendingSunOnly;

        return PublishAsync(
            _discovery.SwitchStateTopic(HaDiscovery.TargetSunOnlySwitch),
            HaDiscovery.SwitchState(sunOnly),
            retain: true,
            cancellationToken);
    }

    // As sun only: the running request outranks the held switch. The deprecated alias reads the same.
    private async Task PublishTargetPriceLimitStateAsync(CancellationToken cancellationToken)
    {
        var on = (_target.Request is { } request ? request.Constraints?.PriceLimit : _pendingPriceLimit)?.Enabled == true;

        await PublishAsync(
            _discovery.SwitchStateTopic(HaDiscovery.TargetPriceLimitSwitch), HaDiscovery.SwitchState(on), retain: true, cancellationToken).ConfigureAwait(false);
        await PublishAsync(
            _discovery.SwitchStateTopic(HaDiscovery.TargetLowTariffOnlySwitch), HaDiscovery.SwitchState(on), retain: true, cancellationToken).ConfigureAwait(false);
    }

    // The numbers carry the values the controller is actually using, so an HA restart (or a second
    // dashboard) sees the truth rather than whatever was last typed into a box.
    private async Task PublishNumberStatesAsync(CancellationToken cancellationToken)
    {
        foreach (var (objectId, value) in CurrentNumberValues())
        {
            await PublishAsync(
                _discovery.NumberStateTopic(objectId),
                value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                retain: true,
                cancellationToken).ConfigureAwait(false);
        }
    }

    internal IEnumerable<(string ObjectId, double Value)> CurrentNumberValues()
    {
        yield return (HaDiscovery.MinBatterySocNumber, _forecastSettings.MinBatterySocFloorPercent);
        yield return (HaDiscovery.ResumeMarginNumber, _forecastSettings.FloorResumeMarginPercent);

        // The active request outranks whatever was last typed: a target set from the web UI has to
        // show up here too, or the two surfaces would disagree about what the car is being charged to.
        yield return (HaDiscovery.TargetEnergyNumber, (_target.Request?.RequiredEnergyWh ?? _pendingEnergyWh) / 1000);
        yield return (HaDiscovery.TargetRestSocNumber, _target.Request?.RestSocPercent ?? _pendingRestSocPercent);

        // ...and the same rule for the fast charge's boxes: a running limit outranks whatever was last
        // typed, so a fast charge started from the web UI shows up here too.
        yield return (HaDiscovery.FastEnergyNumber, (_fast.Limit?.RequiredEnergyWh ?? _pendingFastEnergyWh) / 1000);
        yield return (HaDiscovery.FastTargetSocNumber, _fast.Limit?.TargetSocPercent ?? _pendingFastSocPercent);

        if (_solarGrid is not null)
        {
            yield return (HaDiscovery.MinSolarSurplusNumber, _solarGrid.MinSurplusWatts);
        }

        // The limits, or the low tariff's price where none is set yet: what turning the switch on would use.
        if (_priceLimits is not null)
        {
            foreach (var (_, numberId, mode, _) in HaDiscovery.PriceLimitControls)
            {
                if ((_priceLimits.LimitFor(mode).MaxPerKwh ?? LowPrice) is { } max)
                {
                    yield return (numberId, (double)max);
                }
            }
        }

        var targetMax = (_target.Request?.Constraints?.PriceLimit is { } running ? running.MaxPerKwh : _pendingPriceLimitMax) ?? LowPrice;
        if (targetMax is { } shown)
        {
            yield return (HaDiscovery.TargetPriceLimitNumber, (double)shown);
        }
    }

    // The departure as text, echoed back so a Home Assistant restart (or a second dashboard) sees what
    // is actually being worked to rather than an empty box.
    private Task PublishTextStatesAsync(CancellationToken cancellationToken)
    {
        var text = _target.Request is { } request
            ? TimeZoneInfo.ConvertTime(request.DepartBy, _timeProvider.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : _pendingDepartureText;

        return PublishTextStatesAsync(text, cancellationToken);
    }

    private async Task PublishTextStatesAsync(string targetDeparture, CancellationToken cancellationToken)
    {
        await PublishAsync(
            _discovery.TextStateTopic(HaDiscovery.TargetDepartureText), targetDeparture, retain: true, cancellationToken)
            .ConfigureAwait(false);

        // A running limit outranks whatever was last typed, like the numbers and the basis: it says what
        // the charge is actually waiting for.
        var fast = _fast.Limit?.DepartBy is { } departure
            ? TimeZoneInfo.ConvertTime(departure, _timeProvider.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : _pendingFastDepartureText;

        await PublishAsync(
            _discovery.TextStateTopic(HaDiscovery.FastDepartureText), fast, retain: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private Task OnMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs e) =>
        HandleCommandAsync(e.ApplicationMessage.Topic, e.ApplicationMessage.ConvertPayloadToString());

    /// <summary>
    /// Routes one incoming command. Split out from the MQTTnet event so the command surface — which
    /// button does what, and what a payload that isn't a press does — can be tested without a broker.
    /// </summary>
    internal Task HandleCommandAsync(string topic, string? payload)
    {
        if (topic == _discovery.StopServiceCommandTopic)
        {
            return OnStopServiceCommandAsync(payload);
        }

        if (topic == _discovery.ActivateTargetCommandTopic)
        {
            return OnActivateTargetAsync(payload);
        }

        foreach (var (objectId, mode, _, _) in HaDiscovery.StartButtons)
        {
            if (topic == _discovery.ButtonCommandTopic(objectId))
            {
                return OnStartAsync(mode, payload);
            }
        }

        if (topic == _discovery.ChargeOffCommandTopic)
        {
            return OnChargeOffAsync(payload);
        }

        foreach (var objectId in HaDiscovery.SelectObjectIds)
        {
            if (topic == _discovery.SelectCommandTopic(objectId))
            {
                return OnSelectCommandAsync(objectId, payload);
            }
        }

        foreach (var objectId in HaDiscovery.TextObjectIds)
        {
            if (topic == _discovery.TextCommandTopic(objectId))
            {
                return OnTextCommandAsync(objectId, payload);
            }
        }

        if (_batteryHoldEnabled && topic == _discovery.BatteryHoldCommandTopic)
        {
            return OnBatteryHoldCommandAsync(payload);
        }

        if (topic == _discovery.SwitchCommandTopic(HaDiscovery.TargetSunOnlySwitch))
        {
            return OnSunOnlyCommandAsync(payload);
        }

        if (topic == _discovery.SwitchCommandTopic(HaDiscovery.TargetPriceLimitSwitch))
        {
            return OnTargetPriceLimitCommandAsync(HaDiscovery.TargetPriceLimitSwitch, payload, lowTariffAlias: false);
        }

        if (topic == _discovery.SwitchCommandTopic(HaDiscovery.TargetLowTariffOnlySwitch))
        {
            return OnTargetPriceLimitCommandAsync(HaDiscovery.TargetLowTariffOnlySwitch, payload, lowTariffAlias: true);
        }

        if (topic == _discovery.SwitchCommandTopic(HaDiscovery.UntilFullSwitch))
        {
            return OnUntilFullCommandAsync(payload);
        }

        foreach (var (switchId, _, mode, _) in HaDiscovery.PriceLimitControls)
        {
            if (topic == _discovery.SwitchCommandTopic(switchId))
            {
                return OnPriceLimitCommandAsync(switchId, mode, payload, lowTariffAlias: false);
            }
        }

        foreach (var (objectId, mode, _) in HaDiscovery.LowTariffSwitches)
        {
            if (topic == _discovery.SwitchCommandTopic(objectId))
            {
                return OnPriceLimitCommandAsync(objectId, mode, payload, lowTariffAlias: true);
            }
        }

        foreach (var objectId in HaDiscovery.NumberObjectIds)
        {
            if (topic == _discovery.NumberCommandTopic(objectId))
            {
                return OnNumberCommandAsync(objectId, payload);
            }
        }

        return Task.CompletedTask;
    }

    // A press writes the charger's use-mode and only then selects the strategy, so a mode that could
    // not be started is not reported as running. There is no state topic to echo to: a button has none,
    // and what the dashboard shows next is the Charge mode sensor on the next status publish.
    private async Task OnStartAsync(ChargeControlMode mode, string? payload)
    {
        if (!HaDiscovery.IsPress(payload))
        {
            _logger.LogWarning("Ignoring '{Payload}' on the {Mode} start topic.", payload, mode);
            return;
        }

        // The amount, before the mode and in that order, for the reason the targeted request is set
        // first: the controller reads both in one cycle. A rejection stops the press here rather than
        // starting a charge that would run to full when a number was asked for.
        if (mode == ChargeControlMode.FastNoBattery && !ApplyPendingFastLimit())
        {
            return;
        }

        var result = await _actions.StartAsync(mode, "Home Assistant").ConfigureAwait(false);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Starting {Mode} from Home Assistant failed: {Message}", mode, result.Message);

            // A charger that refused Fast leaves the mode where it was, and would leave the limit
            // standing with nothing driving it -- ready to end somebody else's charge later.
            if (mode == ChargeControlMode.FastNoBattery)
            {
                _fast.Clear("Home Assistant");
            }

            return;
        }

        // Straight away rather than at the next StatusInterval: the sensor is the only feedback a
        // press gets, and a dashboard that shows nothing for 30 seconds reads as a button that did
        // nothing.
        await PublishStatusAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Turns the basis and whichever box it reads into the limit the mode will stop at, through the same
    /// factory the web tab and the API use — so all three doors reject the same things for the same
    /// reasons. Returns false when the press should not go through.
    ///
    /// <para>Full clears rather than leaves standing: a limit from an earlier charge, still set because
    /// nobody thought to remove it, would otherwise quietly end a charge that was asked to run to
    /// full.</para>
    /// </summary>
    private bool ApplyPendingFastLimit()
    {
        var composed = FastChargeLimitFactory.Create(
            basis: _pendingFastBasis,
            energyWh: _pendingFastEnergyWh,
            targetSocPercent: _pendingFastSocPercent,
            vehicleSoc: VehicleSocBasis.From(
                _vehicle?.GetCurrentState(), _vehicleOptions.MaxAge, _timeProvider.GetUtcNow()),
            pack: _pack,
            now: _timeProvider.GetUtcNow(),
            departBy: _pendingFastDeparture,
            maxHorizon: _targetedOptions.MaxHorizon);

        if (!composed.Accepted)
        {
            // Logged and dropped, like every other refused press from this surface: a button has no way
            // to put a message in front of anybody, and starting anyway would be worse than doing
            // nothing.
            _logger.LogWarning("Charge fast pressed but the amount was refused: {Reason}", composed.Error);
            return false;
        }

        if (composed.Limit is { } limit)
        {
            _fast.Set(limit, "Home Assistant");
        }
        else
        {
            _fast.Clear("Home Assistant");
        }

        return true;
    }

    private async Task OnChargeOffAsync(string? payload)
    {
        if (!HaDiscovery.IsPress(payload))
        {
            _logger.LogWarning("Ignoring '{Payload}' on the charge-off topic.", payload);
            return;
        }

        var result = await _actions.StopAsync("Home Assistant").ConfigureAwait(false);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Stopping charging from Home Assistant: {Message}", result.Message);
        }

        await PublishStatusAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // The one command with no echo and no state topic: a button has no state, and by the time Home
    // Assistant could read one this worker is on its way down. The acknowledgement the dashboard
    // actually sees is the availability topic going "offline" as the loop below exits, which
    // MarkOfflineAndDisconnectAsync publishes on the way out.
    //
    // Nothing is published from here on purpose -- the shutdown this starts disposes the client, and
    // racing a publish against that would only produce a logged failure in the last second of the run.
    private Task OnStopServiceCommandAsync(string? payload)
    {
        if (!HaDiscovery.IsPress(payload))
        {
            _logger.LogWarning(
                "Ignoring '{Payload}' on the stop-service topic; only '{Press}' stops the service.",
                payload,
                HaDiscovery.PayloadPress);
            return Task.CompletedTask;
        }

        _shutdown.RequestStop("Home Assistant");
        return Task.CompletedTask;
    }

    private Task OnBatteryHoldCommandAsync(string? payload)
    {
        if (HaDiscovery.TryParseSwitch(payload, out var hold))
        {
            _batteryHold.Set(hold, "Home Assistant");
        }
        else
        {
            _logger.LogWarning("Ignoring unknown battery hold command '{Payload}'.", payload);
        }

        // Echo the requested state so the HA switch settles immediately; the next status publish
        // replaces it with what is actually armed on the inverter.
        return PublishAsync(
            _discovery.BatteryHoldStateTopic, HaDiscovery.SwitchState(_batteryHold.Hold), retain: true, CancellationToken.None);
    }

    // On keeps the limit last set (or the low tariff's price); the deprecated alias always takes the low tariff's price.
    // A refusal (no tariff, no price) is logged and the switch springs back to what the controller uses.
    private Task OnPriceLimitCommandAsync(string objectId, ChargeControlMode mode, string? payload, bool lowTariffAlias)
    {
        if (_priceLimits is null)
        {
            return Task.CompletedTask;
        }

        if (HaDiscovery.TryParseSwitch(payload, out var on))
        {
            var current = _priceLimits.LimitFor(mode);
            var limit = on
                ? new ChargePriceLimit(true, lowTariffAlias ? LowPrice : current.MaxPerKwh ?? LowPrice)
                : current with { Enabled = false };
            var result = _priceLimits.Set(mode, limit, "Home Assistant");
            if (result != PriceLimitSetResult.Accepted)
            {
                _logger.LogWarning("Home Assistant's {ObjectId} could not be turned on: {Result}.", objectId, result);
            }
        }
        else
        {
            _logger.LogWarning("Ignoring unknown command '{Payload}' for {ObjectId}.", payload, objectId);
        }

        return Task.WhenAll(PublishPriceLimitStatesAsync(CancellationToken.None), PublishNumberStatesAsync(CancellationToken.None));
    }

    // Starts nothing: with Forecasted not running it only says how the next Forecasted session ends.
    private Task OnUntilFullCommandAsync(string? payload)
    {
        if (_untilFull is null)
        {
            return Task.CompletedTask;
        }

        if (HaDiscovery.TryParseSwitch(payload, out var on))
        {
            _untilFull.SetUntilFull(on, "Home Assistant");
        }
        else
        {
            _logger.LogWarning("Ignoring unknown command '{Payload}' for {ObjectId}.", payload, HaDiscovery.UntilFullSwitch);
        }

        return PublishAsync(
            _discovery.SwitchStateTopic(HaDiscovery.UntilFullSwitch), HaDiscovery.SwitchState(_untilFull.UntilFull), retain: true, CancellationToken.None);
    }

    // Held, not applied, like the energy and the priority: the button is what makes it part of a request.
    private Task OnSunOnlyCommandAsync(string? payload)
    {
        if (HaDiscovery.TryParseSwitch(payload, out var on))
        {
            _pendingSunOnly = on;
        }
        else
        {
            _logger.LogWarning("Ignoring unknown command '{Payload}' for {ObjectId}.", payload, HaDiscovery.TargetSunOnlySwitch);
        }

        return PublishSunOnlyStateAsync(CancellationToken.None);
    }

    // Held until the button, like sun only (#382). On with no limit typed is the low tariff's price, read when the
    // plan is built; the deprecated alias always means that.
    private Task OnTargetPriceLimitCommandAsync(string objectId, string? payload, bool lowTariffAlias)
    {
        if (HaDiscovery.TryParseSwitch(payload, out var on))
        {
            _pendingPriceLimit = on ? new ChargePriceLimit(true, lowTariffAlias ? null : _pendingPriceLimitMax) : null;
        }
        else
        {
            _logger.LogWarning("Ignoring unknown command '{Payload}' for {ObjectId}.", payload, objectId);
        }

        return PublishTargetPriceLimitStateAsync(CancellationToken.None);
    }

    private Task OnNumberCommandAsync(string objectId, string? payload)
    {
        if (!double.TryParse(payload, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            _logger.LogWarning("Ignoring unparseable value '{Payload}' for {ObjectId}.", payload, objectId);
            return Task.CompletedTask;
        }

        switch (objectId)
        {
            case HaDiscovery.MinBatterySocNumber:
                _forecastSettings.SetMinBatterySocFloorPercent(value, "Home Assistant");
                break;
            case HaDiscovery.ResumeMarginNumber:
                _forecastSettings.SetFloorResumeMarginPercent(value, "Home Assistant");
                break;
            case HaDiscovery.TargetEnergyNumber:
                // Held, not applied: the button is what turns an amount into a promise.
                _pendingEnergyWh = Math.Max(0, value) * 1000; // the HA number is in kWh
                break;
            case HaDiscovery.TargetRestSocNumber:
                _pendingRestSocPercent = Math.Clamp(value, 0, 100);
                break;
            case HaDiscovery.FastEnergyNumber:
                // Held like the targeted energy above: an amount typed is not a limit until the button
                // is pressed.
                _pendingFastEnergyWh = Math.Max(0, value) * 1000; // the HA number is in kWh
                break;
            case HaDiscovery.FastTargetSocNumber:
                _pendingFastSocPercent = Math.Clamp(value, 0, 100);
                break;
            case HaDiscovery.TargetPriceLimitNumber:
                // Held like the energy: a limit typed is part of a request only once the button is pressed.
                _pendingPriceLimitMax = (decimal)value;
                if (_pendingPriceLimit is { Enabled: true })
                {
                    _pendingPriceLimit = new ChargePriceLimit(true, _pendingPriceLimitMax);
                }

                break;
            case var id when _priceLimits is not null && HaDiscovery.PriceLimitControls.FirstOrDefault(control => control.NumberId == id) is { NumberId: not null } control:
                // Applied at once: it steers a running mode. Out of range is refused, and the echo below shows so.
                _priceLimits.Set(control.Mode, _priceLimits.LimitFor(control.Mode) with { MaxPerKwh = (decimal)value }, "Home Assistant");
                break;
            case HaDiscovery.MinSolarSurplusNumber when _solarGrid is not null:
                // Applied at once, like the forecast numbers: it steers a running mode, and there is no
                // button that would turn it into anything more than it already is.
                _solarGrid.SetMinSurplusWatts(value, "Home Assistant");
                break;
            default:
                return Task.CompletedTask;
        }

        // Echo back what was actually stored (the setters clamp), so a rejected value doesn't leave the
        // HA box showing something the controller isn't using.
        return PublishNumberStatesAsync(CancellationToken.None);
    }

    // The priority as text, echoed back so a Home Assistant restart sees what is actually being worked
    // to. The running request outranks whatever was last selected, exactly as the energy number does.
    private async Task PublishSelectStatesAsync(CancellationToken cancellationToken)
    {
        var priority = _target.Request?.Priority ?? _pendingPriority;

        await PublishAsync(
            _discovery.SelectStateTopic(HaDiscovery.TargetPrioritySelect),
            priority.ToString(),
            retain: true,
            cancellationToken).ConfigureAwait(false);

        // A running limit outranks the selection, like the numbers: it says what the charge is actually
        // stopping at, which is not always what the box was last set to.
        var basis = _fast.Limit is { } limit
            ? (limit.IsSocBased ? FastChargeBasis.Soc : FastChargeBasis.Energy)
            : _pendingFastBasis;

        await PublishAsync(
            _discovery.SelectStateTopic(HaDiscovery.FastBasisSelect),
            basis.ToString(),
            retain: true,
            cancellationToken).ConfigureAwait(false);
    }

    private Task OnSelectCommandAsync(string objectId, string? payload)
    {
        switch (objectId)
        {
            case HaDiscovery.TargetPrioritySelect:
                if (!Enum.TryParse<TargetedChargePriority>(payload, ignoreCase: true, out var priority))
                {
                    _logger.LogWarning(
                        "Ignoring unrecognised charge priority '{Payload}'; expected Cheapest or JustInTime.", payload);
                    return Task.CompletedTask;
                }

                // Held like the energy and the departure: a priority chosen and not yet activated is not
                // a request, and the button is what makes all four of them one.
                _pendingPriority = priority;
                break;

            case HaDiscovery.FastBasisSelect:
                if (!Enum.TryParse<FastChargeBasis>(payload, ignoreCase: true, out var basis))
                {
                    _logger.LogWarning(
                        "Ignoring unrecognised fast charge basis '{Payload}'; expected Full, Energy or Soc.", payload);
                    return Task.CompletedTask;
                }

                _pendingFastBasis = basis;
                break;

            default:
                return Task.CompletedTask;
        }

        return PublishSelectStatesAsync(CancellationToken.None);
    }

    private Task OnTextCommandAsync(string objectId, string? payload)
    {
        if (objectId == HaDiscovery.FastDepartureText)
        {
            return OnFastDepartureCommandAsync(payload);
        }

        if (objectId != HaDiscovery.TargetDepartureText)
        {
            return Task.CompletedTask;
        }

        // Clearing the box is a thing to mean, not a typo (issue #117): it says "no departure", which is
        // the state the controller itself publishes whenever no target is in hand. Before the pattern
        // admitted an empty value nobody could send one, so this arrived only as a complaint in the log.
        if (string.IsNullOrWhiteSpace(payload))
        {
            _pendingDeparture = null;
            _pendingDepartureText = string.Empty;
            return PublishTextStatesAsync(CancellationToken.None);
        }

        if (!HaDiscovery.TryParseDeparture(payload, _timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone, out var departure))
        {
            _logger.LogWarning(
                "Ignoring unparseable departure time '{Payload}'; expected HH:mm or yyyy-MM-dd HH:mm.", payload);
            return Task.CompletedTask;
        }

        _pendingDeparture = departure;
        _pendingDepartureText = TimeZoneInfo.ConvertTime(departure, _timeProvider.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        // Echoed as the resolved timestamp rather than what was typed: "07:00" and "tomorrow 07:00" are
        // the same request, and only one of them can be read back a day later without ambiguity.
        return PublishTextStatesAsync(CancellationToken.None);
    }

    // The fast charge's departure (#122), on exactly the terms the targeted one is held on: parsed the
    // same way, echoed back as the resolved timestamp, and clearable -- an empty box says "charge now",
    // which is this mode's default and a thing somebody will want to go back to.
    private Task OnFastDepartureCommandAsync(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            _pendingFastDeparture = null;
            _pendingFastDepartureText = string.Empty;
            return PublishTextStatesAsync(CancellationToken.None);
        }

        if (!HaDiscovery.TryParseDeparture(payload, _timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone, out var departure))
        {
            _logger.LogWarning(
                "Ignoring unparseable fast charge departure '{Payload}'; expected HH:mm or yyyy-MM-dd HH:mm.", payload);
            return Task.CompletedTask;
        }

        _pendingFastDeparture = departure;
        _pendingFastDepartureText = TimeZoneInfo.ConvertTime(departure, _timeProvider.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        return PublishTextStatesAsync(CancellationToken.None);
    }

    // The two halves become a request here, in the same order the web page applies them: the request
    // first, then the mode, so the controller never sees a cycle of Targeted with nothing to aim at.
    private async Task OnActivateTargetAsync(string? payload)
    {
        if (!HaDiscovery.IsPress(payload))
        {
            _logger.LogWarning("Ignoring '{Payload}' on the activate-target topic.", payload);
            return;
        }

        if (_pendingEnergyWh <= 0 || _pendingDeparture is not { } departure)
        {
            _logger.LogWarning(
                "Activate target pressed with nothing to activate: set both Target energy and Departure time first.");
            return;
        }

        // Sun only rules Just in time out, as the web form does by greying it: holding the last stretch
        // back with no grid to make up a cloudy hour can only lose sun. A switch can't grey a select, so
        // the press says so in the log and charges as cheaply as it can.
        var priority = _pendingPriority;
        if (_pendingSunOnly && priority == TargetedChargePriority.JustInTime)
        {
            _logger.LogWarning("Just in time asked for with Sun only on; charging as Cheapest, since a hold with no grid can only lose sun.");
            priority = TargetedChargePriority.Cheapest;
        }

        // A hold needs the car's SOC and a configured capacity to place a rest point. Without both the
        // factory still marks the request JustInTime but holds nothing -- warned about rather than left
        // silent, because a hold that quietly did not happen is the worst of the outcomes.
        if (priority == TargetedChargePriority.JustInTime
            && (_vehicle?.GetCurrentState()?.SocPercent is null || !_pack.CanTargetSoc))
        {
            _logger.LogWarning(
                "Just-in-time asked for, but there is no car SOC and/or no Ev:Vehicles:0:BatteryCapacityKWh to "
                + "measure a {Rest:F0}% rest point from; charging without a hold.",
                _pendingRestSocPercent);
        }

        // The same factory the web tab and the API compose through (#251), so all three doors reject
        // the same things -- a departure past, or past the horizon -- and split the tail the same way.
        var now = _timeProvider.GetUtcNow();
        var composed = TargetedChargeRequestFactory.Create(
            departBy: departure,
            energyWh: _pendingEnergyWh,
            targetSocPercent: null,
            priority: priority,
            restSocPercent: _pendingRestSocPercent,
            vehicleSoc: VehicleSocBasis.From(_vehicle?.GetCurrentState(), _vehicleOptions.MaxAge, now),
            limits: new TargetedChargeRequestLimits(
                _targetedOptions.MaxHorizon,
                _pack.BatteryCapacityWh,
                _pack.ChargeEfficiency,
                _targetedOptions.JustInTime.RestSocPercent),
            now: now,
            // Sun only wins when both are on: it already buys nothing at any hour.
            constraints: TargetedChargeConstraints.Of(_pendingSunOnly, _pendingPriceLimit));

        if (composed.Request is not { } request)
        {
            _logger.LogWarning("Activate target pressed but the request was refused: {Reason}", composed.Error);
            return;
        }

        _target.Set(request, "Home Assistant");
        await OnStartAsync(ChargeControlMode.Targeted, payload).ConfigureAwait(false);
    }

    private async Task PublishAsync(string topic, string payload, bool retain, CancellationToken cancellationToken)
    {
        if (_client is null)
        {
            return;
        }

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithRetainFlag(retain)
            .Build();

        await _client.PublishAsync(message, cancellationToken).ConfigureAwait(false);
    }

    private async Task MarkOfflineAndDisconnectAsync()
    {
        if (_client is null || !_client.IsConnected)
        {
            return;
        }

        try
        {
            await PublishAsync(_discovery.AvailabilityTopic, HaDiscovery.PayloadOffline, retain: true, CancellationToken.None).ConfigureAwait(false);
            await _client.DisconnectAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to cleanly disconnect from the MQTT broker.");
        }
    }

    public override void Dispose()
    {
        _client?.Dispose();
        base.Dispose();
    }
}
