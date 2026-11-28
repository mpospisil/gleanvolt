using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Hosting.Vehicles.External;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// A forgotten car plugin takes its reading with it: once the owner presses Forget, the car is not read, and a reading
/// left in the holder would still be quoted by every page, the planner and Home Assistant.
/// </summary>
public sealed class ForgottenCarPluginWatcherTests
{
    private static readonly VehicleState AReading = new(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), SocPercent: 58, SourceId: "volkswagen");

    private readonly Providers _providers = new();
    private readonly VehicleStateHolder _holder = new();

    [Fact]
    public async Task ForgettingTheRememberedPluginClearsTheReading()
    {
        _providers.Remembered = "volkswagen";
        await StartAsync();
        _holder.Set(AReading);

        _providers.Remembered = null;
        _providers.RaiseChanged();

        Assert.Null(_holder.GetCurrentState());
    }

    [Fact]
    public async Task AnyOtherChangeKeepsTheReading()
    {
        _providers.Remembered = "volkswagen";
        await StartAsync();
        _holder.Set(AReading);

        // A disconnect, a reading, the token: the plugin is still remembered.
        _providers.RaiseChanged();

        Assert.Equal(AReading, _holder.GetCurrentState());
    }

    [Fact]
    public async Task WithNothingRememberedNothingIsCleared()
    {
        await StartAsync();
        _holder.Set(AReading);

        _providers.RaiseChanged();

        Assert.Equal(AReading, _holder.GetCurrentState());
    }

    [Fact]
    public async Task APluginRememberedAfterTheStartIsWatchedToo()
    {
        await StartAsync();
        _providers.Remembered = "skoda";
        _providers.RaiseChanged();
        _holder.Set(AReading);

        _providers.Remembered = null;
        _providers.RaiseChanged();

        Assert.Null(_holder.GetCurrentState());
    }

    [Fact]
    public async Task AfterStoppingItNoLongerListens()
    {
        _providers.Remembered = "volkswagen";
        var watcher = await StartAsync();
        await watcher.StopAsync(CancellationToken.None);
        _holder.Set(AReading);

        _providers.Remembered = null;
        _providers.RaiseChanged();

        Assert.Equal(AReading, _holder.GetCurrentState());
    }

    private async Task<ForgottenCarPluginWatcher> StartAsync()
    {
        var watcher = new ForgottenCarPluginWatcher(_providers, _holder);
        await watcher.StartAsync(CancellationToken.None);
        return watcher;
    }

    /// <summary>The car kind and what it remembers; every other member is unused here.</summary>
    private sealed class Providers : IExternalProviders
    {
        public string? Remembered { get; set; }

        public IReadOnlyList<ExternalProviderStatus> All =>
        [
            new ExternalProviderStatus("vehicle", "Car", "/providers/vehicle", true, ExternalProviderState.Waiting, RememberedProviderId: Remembered),
        ];

        public IReadOnlyList<PairingRequestView> Pairing => [];

        public event Action? Changed;

        public void RaiseChanged() => Changed?.Invoke();

        public Task<string> CreateTokenAsync() => throw new NotSupportedException();

        public string? ReadToken() => null;

        public Task<bool> AcceptPairingAsync(string id) => throw new NotSupportedException();

        public void RejectPairing(string id) => throw new NotSupportedException();
    }
}
