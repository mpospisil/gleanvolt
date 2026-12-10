namespace Gleanvolt.Providers.Contracts.GridPrice;

/// <summary>The grid-price kind's contract version, and where its hub is.</summary>
public static class GridPriceContract
{
    /// <summary>The kind's id, also the token's kind.</summary>
    public const string Kind = "grid-price";

    /// <summary>Changes only when an older provider would be misread.</summary>
    public const int Major = 1;

    /// <summary>Grows with every addition an older provider can ignore.</summary>
    public const int Minor = 0;

    /// <summary>The hub's path on Gleanvolt's web port.</summary>
    public const string HubPath = "/providers/grid-price";
}

/// <summary>
/// The grid-price hub: a provider publishes, slot by slot, what a kWh bought from the grid costs and what a kWh
/// sold to it earns. Gleanvolt merges what it accepts into a stored price history, connected or not.
/// </summary>
public interface IGridPriceHub : IProviderHub<GridPriceWelcome>
{
    /// <summary>
    /// Merges the slots into the stored price history, after they pass every check; on any problem
    /// nothing changes and the problems come back. A slot is skipped when any stored slot it overlaps
    /// has already ended; otherwise every stored slot it overlaps is replaced by it, both directions.
    /// </summary>
    Task<PublishResult> Publish(GridPriceData data);
}

/// <summary>What the grid-price hub may send its provider.</summary>
public interface IGridPriceClient : IProviderClient
{
    /// <summary>
    /// Gleanvolt would like fresh data. Answer with <see cref="IGridPriceHub.Publish"/>, quoting
    /// <see cref="RefreshRequest.Id"/> in <see cref="GridPriceData.InReplyTo"/>.
    /// </summary>
    Task RefreshRequested(RefreshRequest request);
}

/// <summary>An accepted grid-price hello: what the provider needs to build slots Gleanvolt can use.</summary>
public sealed record GridPriceWelcome : Welcome
{
    /// <summary>The installation's IANA time zone, e.g. "Europe/Prague".</summary>
    public string TimeZone { get; init; } = string.Empty;

    /// <summary>The ISO 4217 code every price must be in, e.g. "CZK".</summary>
    public string Currency { get; init; } = string.Empty;
}

/// <summary>One direction's price in a slot, per kWh in <see cref="GridPriceWelcome.Currency"/>. Either may be negative.</summary>
/// <param name="SpotPerKwh">The raw market price, without any fee, distribution or tax.</param>
/// <param name="FinalPerKwh">
/// The price on the owner's terms as the provider knows them. For import: what the owner pays <i>before
/// distribution</i>, which Gleanvolt adds from its tariff for a spot customer. For export: what the owner is paid.
/// </param>
public sealed record GridSlotPrice(decimal SpotPerKwh, decimal FinalPerKwh);

/// <summary>One stretch with a single price each way, half-open: from <see cref="Start"/> up to, not including, <see cref="End"/>.</summary>
/// <param name="Start">In UTC.</param>
/// <param name="End">In UTC, 5 to 60 minutes after <paramref name="Start"/>.</param>
/// <param name="Import">What a kWh bought from the grid costs, or null when the provider does not price import.</param>
/// <param name="Export">What a kWh sold to the grid earns, or null when the provider does not price export.</param>
/// <remarks>At least one of <paramref name="Import"/> and <paramref name="Export"/> is set.</remarks>
public sealed record GridPriceSlot(DateTimeOffset Start, DateTimeOffset End, GridSlotPrice? Import, GridSlotPrice? Export);

/// <summary>Grid prices as concrete instants.</summary>
/// <param name="IssuedAt">When the provider made it.</param>
/// <param name="InReplyTo">The request this answers, or null when sent unprompted.</param>
/// <param name="Currency">Must equal <see cref="GridPriceWelcome.Currency"/>.</param>
/// <param name="Slots">
/// 1 to 2000, in time order and not overlapping; gaps are allowed. No slot ends more than 7 days after
/// the moment of publishing, and none starts more than 7 days before it.
/// </param>
public sealed record GridPriceData(
    DateTimeOffset IssuedAt,
    RequestId? InReplyTo,
    string Currency,
    IReadOnlyList<GridPriceSlot> Slots);
