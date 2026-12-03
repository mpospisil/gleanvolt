using System.Globalization;
using System.Net.Sockets;
using Gleanvolt.Core.Interfaces;
using Microsoft.AspNetCore.Connections;

namespace Gleanvolt.Hosting;

/// <summary>
/// The web port another program already holds (#509). Kestrel says it as an <see cref="IOException"/> whose
/// stack trace names neither the setting that moves the port nor how to find the program, and in a container
/// that trace repeats on every restart. This turns it into one line that says both, for the way Gleanvolt
/// was installed. Gleanvolt never picks another port by itself: a port that moves would break bookmarks,
/// <c>gleanvolt.local:8090</c>, and the plugins on the same machine that look for it.
/// </summary>
public static class WebPortInUse
{
    /// <summary>
    /// What to tell the owner when <paramref name="failure"/> is the web port being in use, or null when it
    /// is any other failure.
    /// </summary>
    /// <param name="failure">What the host's start threw.</param>
    /// <param name="port">The configured web port (<c>Web:Port</c>).</param>
    /// <param name="supervisor">What runs Gleanvolt: the .deb's systemd unit, a container, or nothing.</param>
    /// <param name="windows">Whether this is Windows, for the command that finds the program.</param>
    public static string? Describe(Exception failure, int port, ServiceSupervisor supervisor, bool windows)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (!IsAddressInUse(failure))
        {
            return null;
        }

        var other = (port < 65535 ? port + 1 : port - 1).ToString(CultureInfo.InvariantCulture);
        var fix = supervisor switch
        {
            ServiceSupervisor.Systemd =>
                $"set Web__Port={other} in /etc/gleanvolt/gleanvolt.env, then run: sudo systemctl restart gleanvolt",
            ServiceSupervisor.Container =>
                $"set WEB_PORT={other} in the .env beside docker-compose.yml (with docker run: -e Web__Port={other}), then start the container again",
            _ => $"start it with --Web:Port={other}, or set the environment variable Web__Port={other}",
        };
        var finder = windows
            ? $"netstat -ano | findstr :{port} (the last column is the program's PID in Task Manager)"
            : supervisor == ServiceSupervisor.Container
                ? $"on the host, sudo ss -ltnp 'sport = :{port}', or docker ps for another container"
                : $"sudo ss -ltnp 'sport = :{port}'";

        return $"port {port} is already in use by another program, so the web UI can't listen on it. "
            + $"Stop that program, or give Gleanvolt another port: {fix}. Then open Gleanvolt at the new port. "
            + $"To see which program holds port {port}: {finder}.";
    }

    /// <summary>Whether <paramref name="failure"/>, or an exception inside it, is an address already in use.</summary>
    public static bool IsAddressInUse(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        for (var ex = failure; ex is not null; ex = ex.InnerException)
        {
            if (ex is AddressInUseException
                || ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
            {
                return true;
            }
        }

        return false;
    }
}
