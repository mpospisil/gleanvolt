using Gleanvolt.Core.Interfaces;
using Gleanvolt.Core.Models;
using Gleanvolt.Providers.Contracts.Vehicle;

namespace Gleanvolt.Hosting.Vehicles.External;

/// <summary>
/// Clears the car's reading when the owner forgets the car plugin. A remembered car plugin is the car's feed, so a
/// forgotten one leaves no feed, and a reading left in <see cref="VehicleStateHolder"/> would go on being quoted by
/// every page, the planner and Home Assistant as if the car were still read. Every other change, a disconnect
/// included, keeps the reading: a plugin that is only away comes back to it.
/// </summary>
internal sealed class ForgottenCarPluginWatcher(IExternalProviders providers, VehicleStateHolder holder) : IHostedService
{
    private readonly Lock _gate = new();
    private string? _remembered;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _remembered = Remembered();
        }

        providers.Changed += Changed;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        providers.Changed -= Changed;
        return Task.CompletedTask;
    }

    private void Changed()
    {
        bool forgotten;

        lock (_gate)
        {
            var now = Remembered();
            forgotten = _remembered is not null && now is null;
            _remembered = now;
        }

        if (forgotten)
        {
            holder.Clear();
        }
    }

    private string? Remembered() => providers.Find(VehicleContract.Kind)?.RememberedProviderId;
}
