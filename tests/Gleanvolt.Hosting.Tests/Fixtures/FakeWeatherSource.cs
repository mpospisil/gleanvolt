using Gleanvolt.Providers.Client.Weather;
using Gleanvolt.Providers.Contracts.Weather;

namespace Gleanvolt.Hosting.Tests.Fixtures;

/// <summary>
/// A weather provider's source that answers one fixed reading and counts the questions: what the weather
/// hub's tests need from a provider, shaped like what the OpenWeather plugin sends.
/// </summary>
public sealed class FakeWeatherSource : IWeatherSource
{
    /// <summary>The reading's observation time.</summary>
    public const long ObservedAt = 1787417210;

    /// <summary>The reading answered: clear sky, 19.62 °C, 1017 hPa.</summary>
    public static WeatherData Reading { get; } = new(
        DateTimeOffset.FromUnixTimeSeconds(ObservedAt),
        TemperatureCelsius: 19.62,
        PressurePascals: 101_700,
        HumidityPercent: 51,
        CloudsPercent: 5,
        VisibilityMetres: 10_000,
        Condition: "Clear",
        ConditionDescription: "clear sky",
        Sunrise: DateTimeOffset.FromUnixTimeSeconds(1787370925),
        Sunset: DateTimeOffset.FromUnixTimeSeconds(1787421524));

    private int _calls;

    /// <summary>When true the source has nothing to send, as a plugin without its key.</summary>
    public bool NothingToSend { get; set; }

    /// <summary>How many times it was asked.</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>The site of the last question.</summary>
    public WeatherSite? LastSite { get; private set; }

    public Task<WeatherData?> GetReadingAsync(WeatherSite site, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        LastSite = site;
        return Task.FromResult<WeatherData?>(NothingToSend ? null : Reading);
    }
}
