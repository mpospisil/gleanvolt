using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Strategies;

/// <summary>Decides grid export from the export spot price.</summary>
public static class GridExportPriceRule
{
    /// <summary>
    /// Export is on when the slot covering <paramref name="now"/> pays at least
    /// <paramref name="minimumPerKwh"/>. A slot covers <c>Start &lt;= now &lt; End</c>. With no covering
    /// slot in the site currency, export is off: an unknown price is not worth the risk of paying to export.
    /// </summary>
    /// <param name="slots">Candidate export price slots.</param>
    /// <param name="now">The instant to decide for.</param>
    /// <param name="minimumPerKwh">The lowest acceptable price, in the site currency. May be negative.</param>
    /// <param name="siteCurrency">ISO 4217 code; slots in another currency are ignored.</param>
    public static GridExportDecision Decide(
        IReadOnlyList<ExportPrice> slots, DateTimeOffset now, decimal minimumPerKwh, string siteCurrency)
    {
        var currency = siteCurrency.Trim();
        var slot = slots.FirstOrDefault(s =>
            s.Start <= now && now < s.End
            && string.Equals(s.Currency.Trim(), currency, StringComparison.OrdinalIgnoreCase));

        if (slot is null)
        {
            return new GridExportDecision(false, GridExportReason.NoPrice);
        }

        return slot.PricePerKwh >= minimumPerKwh
            ? new GridExportDecision(true, GridExportReason.PriceAtOrAboveMinimum)
            : new GridExportDecision(false, GridExportReason.PriceBelowMinimum);
    }
}
