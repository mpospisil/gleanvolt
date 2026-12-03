using System.Net;
using System.Net.Sockets;
using Gleanvolt.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Gleanvolt.Hosting.Tests;

/// <summary>#509: a web port another program holds is said in one clear line, with the setting that changes it.</summary>
public sealed class WebPortInUseTests
{
    [Fact]
    public async Task Kestrel_failing_on_a_taken_port_is_recognised()
    {
        // Held the way another app would: on every address, IPv4 and IPv6, as Gleanvolt's ListenAnyIP binds.
        using var holder = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
        holder.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
        holder.Listen();
        var port = ((IPEndPoint)holder.LocalEndPoint!).Port;

        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.Configure<KestrelServerOptions>(kestrel => kestrel.ListenAnyIP(port));
        await using var app = builder.Build();

        var failure = await Record.ExceptionAsync(() => app.StartAsync());

        Assert.NotNull(failure);
        var message = WebPortInUse.Describe(failure, port, ServiceSupervisor.None, windows: false);
        Assert.NotNull(message);
        Assert.Contains($"port {port} is already in use", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_failure_is_not_taken_for_a_taken_port()
    {
        Assert.Null(WebPortInUse.Describe(new InvalidOperationException("Web:Port must be between 1 and 65535."), 8090, ServiceSupervisor.None, windows: false));
        Assert.Null(WebPortInUse.Describe(new IOException("disk full"), 8090, ServiceSupervisor.Systemd, windows: false));
    }

    [Fact]
    public void A_socket_error_deeper_down_is_recognised_too()
    {
        var failure = new IOException("Failed to bind.", new SocketException((int)SocketError.AddressAlreadyInUse));

        Assert.NotNull(WebPortInUse.Describe(failure, 8090, ServiceSupervisor.None, windows: false));
    }

    [Theory]
    [InlineData(ServiceSupervisor.Systemd, false, "Web__Port=8091 in /etc/gleanvolt/gleanvolt.env", "sudo ss -ltnp 'sport = :8090'")]
    [InlineData(ServiceSupervisor.Container, false, "WEB_PORT", "-e Web__Port=8091")]
    [InlineData(ServiceSupervisor.None, true, "--Web:Port=8091", "netstat -ano | findstr :8090")]
    [InlineData(ServiceSupervisor.None, false, "--Web:Port=8091", "sudo ss -ltnp 'sport = :8090'")]
    public void The_fix_is_said_for_the_way_Gleanvolt_was_installed(ServiceSupervisor supervisor, bool windows, string setting, string finder)
    {
        var message = WebPortInUse.Describe(PortTaken(), 8090, supervisor, windows)!;

        Assert.Contains("port 8090 is already in use", message, StringComparison.Ordinal);
        Assert.Contains(setting, message, StringComparison.Ordinal);
        Assert.Contains(finder, message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_suggested_port_is_never_past_the_last_one()
    {
        var message = WebPortInUse.Describe(PortTaken(), 65535, ServiceSupervisor.None, windows: false)!;

        Assert.Contains("--Web:Port=65534", message, StringComparison.Ordinal);
    }

    private static IOException PortTaken() =>
        new("Failed to bind to address http://[::]:8090: address already in use.",
            new SocketException((int)SocketError.AddressAlreadyInUse));
}
