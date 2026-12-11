namespace Gleanvolt.Core.Models;

/// <summary>
/// A price per kWh as text, the one way every surface writes one: at least two decimals, up to four, trailing zeros
/// dropped. Never rounded to the hundredth, since a tariff's 3.574 shown as 3.57 is a different price: a price limit
/// copied from it held a whole low-tariff afternoon back (2026-12-11).
/// </summary>
public static class PriceText
{
    /// <summary>"3.574", "3.50", written in <paramref name="culture"/>.</summary>
    public static string Format(decimal value, IFormatProvider culture) => value.ToString("0.00##", culture);
}
