using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Gleanvolt.Devices.Hosting;

/// <summary>
/// What a plugin that offers a register snapshot implements: every register its driver uses, read now, the serial
/// number cut to its prefix (<see cref="RegisterSnapshot.TakeAsync"/> with the driver's <see cref="RegisterSnapshotSpec"/>).
/// A snapshot is how a fixture for a driver's tests is made, and how an owner shows a device nobody here has.
/// </summary>
public interface IRegisterSnapshotSource
{
    /// <summary>The snapshot. Reads only; throws when the device can't be read.</summary>
    Task<RegisterDump> TakeSnapshotAsync(CancellationToken cancellationToken);
}

/// <summary>The snapshot's download: <c>GET /snapshot</c>, as <c>&lt;provider id&gt;-snapshot.json</c>.</summary>
public static class SnapshotEndpoint
{
    /// <summary>The path the page's snapshot section links to.</summary>
    public const string Path = "/snapshot";

    /// <summary>Maps the download, answered by the plugin's <see cref="IRegisterSnapshotSource"/>.</summary>
    public static IEndpointConventionBuilder MapSnapshot(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.MapGet(Path, async (HttpContext http, CancellationToken cancellationToken) =>
        {
            var plugin = http.RequestServices.GetRequiredService<PluginInfo>();
            if (http.RequestServices.GetService<IRegisterSnapshotSource>() is not { } source)
            {
                return Results.NotFound();
            }

            RegisterDump dump;
            try
            {
                dump = await source.TakeSnapshotAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }

            var described = dump with
            {
                GleanvoltVersion = string.IsNullOrEmpty(dump.GleanvoltVersion) ? $"{plugin.ProviderId} {plugin.Version}" : dump.GleanvoltVersion,
                CapturedAt = dump.CapturedAt ?? DateTimeOffset.UtcNow,
            };

            return Results.File(
                System.Text.Encoding.UTF8.GetBytes(described.ToJson()), "application/json", $"{plugin.ProviderId}-snapshot.json");
        });
    }
}
