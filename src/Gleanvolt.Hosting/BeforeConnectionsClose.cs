namespace Gleanvolt.Hosting;

/// <summary>
/// Runs shutdown work while the provider plugins are still connected (#540).
///
/// <para>Every charger and inverter is a plugin, and a plugin is a SignalR connection. SignalR closes its
/// connections in an <see cref="IHostApplicationLifetime.ApplicationStopping"/> callback -- before any hosted
/// service's <c>StopAsync</c> runs. Work left to <c>StopAsync</c> that has to reach a device, such as pausing the
/// charger, found no plugin there and failed with <c>ChargerNotConnectedException</c>, leaving the car charging
/// under the last setpoint.</para>
///
/// <para>The work is registered on <c>ApplicationStopping</c> once the host has started. By then the web server
/// has built its pipeline and SignalR has registered its own callback, and a cancellation token runs its
/// callbacks in the reverse order of registration, so this one runs first. It blocks the stopping thread until
/// the work is done; the work keeps its own deadlines.</para>
/// </summary>
public static class BeforeConnectionsClose
{
    /// <summary>Has <paramref name="work"/> run when the host starts to stop, before its connections close.</summary>
    public static void Register(IHostApplicationLifetime lifetime, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        ArgumentNullException.ThrowIfNull(work);

        lifetime.ApplicationStarted.Register(() =>
            lifetime.ApplicationStopping.Register(() => work().GetAwaiter().GetResult()));
    }
}
