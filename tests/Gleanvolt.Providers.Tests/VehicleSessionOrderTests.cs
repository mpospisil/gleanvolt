using Gleanvolt.Providers.Client;
using Gleanvolt.Providers.Client.Vehicle;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Vehicle;
using Gleanvolt.Providers.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Providers.Tests;

/// <summary>
/// Gleanvolt builds the welcome, then attaches the provider, and attaching says the session state at once: a session
/// that opens in between reaches the provider before the welcome does. The welcome is the older of the two then, and
/// must not undo the change, which Gleanvolt never sends again.
/// </summary>
public sealed class VehicleSessionOrderTests : IAsyncLifetime
{
    private static readonly ChargingSessionInfo Open = new(true, DateTimeOffset.UtcNow, "Targeted");

    private WebApplication _app = null!;
    private string _token = string.Empty;

    public async Task InitializeAsync()
    {
        _token = TestHubs.Token(null);
        var builder = TestHubs.CreateBuilder();
        _app = builder.Build();
        TestHubs.UseToken(_app, _token);
        _app.MapHub<SessionBeforeWelcomeHub>(VehicleContract.HubPath);
        await _app.StartAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task ASessionChangeBeforeTheWelcomeIsKept()
    {
        using var connection = new VehicleProviderConnection(
            Options.Create(new ProviderOptions
            {
                Endpoint = TestHubs.Address(_app),
                Token = _token,
                ProviderId = "order-test",
                Name = "Order test",
                Version = "1.0",
                InitialRetryDelay = TimeSpan.FromMilliseconds(50),
                MaxRetryDelay = TimeSpan.FromMilliseconds(200),
            }),
            new NoCar(),
            NullLogger<VehicleProviderConnection>.Instance);
        var changes = new List<ChargingSessionInfo?>();
        connection.SessionChanged += session => { lock (changes) { changes.Add(session); } };

        await connection.StartAsync(CancellationToken.None);
        await PluginHarness.Eventually(() => connection.IsAttached, "the provider should be welcomed");
        await Task.Delay(200);

        // Kept: the welcome never undoes the newer state. Which of the two the client handles first is not fixed (SignalR's
        // client queues a server's call to a loop of its own, and answers the hello at once), so on a busy machine the
        // welcome's closed session can come first and be followed by the open one: only the last word is asserted.
        Assert.Equal(Open, connection.Session);
        lock (changes)
        {
            Assert.Equal(Open, changes[^1]);
        }

        await connection.StopAsync(CancellationToken.None);
    }

    // Says the session opened, then answers the hello with the state from before it did.
    private sealed class SessionBeforeWelcomeHub : Hub<IVehicleClient>, IVehicleHub
    {
        public async Task<VehicleWelcome> Hello(ProviderHello hello)
        {
            await Clients.Caller.ChargingSessionChanged(Open);

            // Long enough for the message to be handled before the answer comes, as it was when CI failed.
            await Task.Delay(150);
            return new VehicleWelcome
            {
                Accepted = true,
                HostVersion = "test",
                ContractMajor = VehicleContract.Major,
                ContractMinor = VehicleContract.Minor,
                Session = ChargingSessionInfo.Closed,
            };
        }

        public Task ReportStatus(ProviderStatus status) => Task.CompletedTask;

        public Task<PublishResult> Publish(VehicleReading reading) => Task.FromResult(new PublishResult(true, []));
    }

    private sealed class NoCar : IVehicleSource
    {
        public Task<VehicleReading?> GetReadingAsync(VehicleInfo info, CancellationToken cancellationToken) =>
            Task.FromResult<VehicleReading?>(null);
    }
}
