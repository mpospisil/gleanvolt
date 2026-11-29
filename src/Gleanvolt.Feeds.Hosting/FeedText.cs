namespace Gleanvolt.Feeds;

/// <summary>The feed plugin's shared texts, in English and Czech.</summary>
public static class FeedText
{
    // The status line.
    public static readonly Words StatusWaiting = new("Waiting for the first request from Gleanvolt.", "Čeká se na první požadavek Gleanvoltu.");
    public static readonly Words StatusHealthy = new("Publishing to Gleanvolt.", "Posílá data Gleanvoltu.");

    // Gleanvolt.
    public static readonly Words LastPublished = new("Last sent", "Naposledy odesláno");
}
