namespace Gleanvolt.Providers.Contracts.ExportPrice;

/// <summary>The export-price kind's contract version, and where its hub is.</summary>
public static class ExportPriceContract
{
    /// <summary>The kind's id, also the token's kind.</summary>
    public const string Kind = "export-price";

    /// <summary>Changes only when an older provider would be misread.</summary>
    public const int Major = 1;

    /// <summary>Grows with every addition an older provider can ignore.</summary>
    public const int Minor = 0;

    /// <summary>The hub's path on Gleanvolt's web port.</summary>
    public const string HubPath = "/providers/export-price";
}

/// <summary>
/// The export-price hub: a provider publishes what the grid pays for each kWh sent into it. Gleanvolt
/// merges what it accepts into a stored price history, connected or not. In this first phase the prices
/// are stored and shown on the Energy page; nothing in charge control acts on them.
/// </summary>
public interface IExportPriceHub : IProviderHub<ExportPriceWelcome>
{
    /// <summary>
    /// Merges the slots into the stored price history, after they pass every check; on any problem
    /// nothing changes and the problems come back. A slot is skipped when any stored slot it overlaps
    /// has already ended; otherwise every stored slot it overlaps is replaced by it.
    /// </summary>
    Task<PublishResult> Publish(ExportPriceData data);
}

/// <summary>What the export-price hub may send its provider.</summary>
public interface IExportPriceClient : IProviderClient
{
    /// <summary>
    /// Gleanvolt would like fresh data. Answer with <see cref="IExportPriceHub.Publish"/>, quoting
    /// <see cref="RefreshRequest.Id"/> in <see cref="ExportPriceData.InReplyTo"/>.
    /// </summary>
    Task RefreshRequested(RefreshRequest request);
}

/// <summary>An accepted export-price hello: what the provider needs to build slots Gleanvolt can use.</summary>
public sealed record ExportPriceWelcome : Welcome
{
    /// <summary>The installation's IANA time zone, e.g. "Europe/Prague".</summary>
    public string TimeZone { get; init; } = string.Empty;

    /// <summary>The ISO 4217 code every price must be in, e.g. "CZK".</summary>
    public string Currency { get; init; } = string.Empty;
}

/// <summary>One stretch with a single price, half-open: from <see cref="Start"/> up to, not including, <see cref="End"/>.</summary>
/// <param name="Start">In UTC.</param>
/// <param name="End">In UTC, 5 to 60 minutes after <paramref name="Start"/>.</param>
/// <param name="PricePerKwh">What the grid pays per exported kWh, in <see cref="ExportPriceWelcome.Currency"/>. May be negative.</param>
public sealed record ExportPriceSlot(DateTimeOffset Start, DateTimeOffset End, decimal PricePerKwh);

/// <summary>Export prices as concrete instants.</summary>
/// <param name="IssuedAt">When the provider made it.</param>
/// <param name="InReplyTo">The request this answers, or null when sent unprompted.</param>
/// <param name="Currency">Must equal <see cref="ExportPriceWelcome.Currency"/>.</param>
/// <param name="Slots">
/// 1 to 2000, in time order and not overlapping; gaps are allowed. No slot ends more than 7 days after
/// the moment of publishing, and none starts more than 7 days before it.
/// </param>
public sealed record ExportPriceData(
    DateTimeOffset IssuedAt,
    RequestId? InReplyTo,
    string Currency,
    IReadOnlyList<ExportPriceSlot> Slots);
