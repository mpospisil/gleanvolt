using Gleanvolt.Providers.Contracts;

namespace Gleanvolt.Providers.Testing;

/// <summary>How a <see cref="InverterTestHub"/> welcomes the plugin and how long it waits for it.</summary>
public sealed class InverterTestHubOptions
{
    /// <summary>Whether the welcome says Gleanvolt is in dry run.</summary>
    public bool DryRun { get; set; }

    /// <summary>The installation's IANA time zone, as the welcome tells the plugin.</summary>
    public string TimeZone { get; set; } = "Europe/Prague";

    /// <summary>The token the plugin must connect with. A new random one when null.</summary>
    public string? Token { get; set; }

    /// <summary>
    /// Whether the hub answers Gleanvolt's two pairing endpoints (<see cref="PairingPaths"/>) and accepts every knock
    /// with its own <see cref="InverterTestHub.Token"/>, for a plugin that starts without a token. True by default;
    /// false answers 404, as a Gleanvolt that predates pairing does.
    /// </summary>
    public bool AcceptPairing { get; set; } = true;

    /// <summary>How long a read, a command or a wait for the plugin may take: 10 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The clock a reading's time is checked against.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;
}
