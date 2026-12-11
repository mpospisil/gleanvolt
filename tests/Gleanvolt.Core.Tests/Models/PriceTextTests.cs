using System.Globalization;
using Gleanvolt.Core.Models;

namespace Gleanvolt.Core.Tests.Models;

/// <summary>A price as text: never rounded away below the fourth decimal (3.574 is not 3.57).</summary>
public sealed class PriceTextTests
{
    [Theory]
    [InlineData("3.574", "3.574")]
    [InlineData("3.5", "3.50")]
    [InlineData("3", "3.00")]
    [InlineData("-0.1234", "-0.1234")]
    public void KeepsUpToFourDecimals(string value, string expected) =>
        Assert.Equal(expected, PriceText.Format(decimal.Parse(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));

    [Fact]
    public void UsesTheCultureGiven() =>
        Assert.Equal("3,574", PriceText.Format(3.574m, CultureInfo.GetCultureInfo("cs-CZ")));
}
