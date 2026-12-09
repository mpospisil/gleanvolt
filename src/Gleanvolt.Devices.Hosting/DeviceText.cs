namespace Gleanvolt.Devices.Hosting;

/// <summary>
/// The words of the device sections every device plugin shares: the address, the search and the recording, in English
/// and Czech. A kind's own text (the charger's, the inverter's) names its device; these don't.
/// </summary>
public static class DeviceText
{
    public static readonly Words Address = new("Address", "Adresa");
    public static readonly Words Port = new("Port", "Port");
    public static readonly Words NotAPort = new("The port is a number from 1 to 65535.", "Port je číslo od 1 do 65535.");
    public static readonly Words AddressNotSet = new("not set", "nenastavena");
    public static readonly Words SourcePage = new("Saved on this page.", "Uloženo na této stránce.");
    public static readonly Words SourceConfiguration = new("From the plugin's configuration.", "Z konfigurace pluginu.");
    public static readonly Words SourceNone = new("No address yet.", "Zatím žádná adresa.");
    public static readonly Words SaveAndCheck = new("Save and check", "Uložit a ověřit");
    public static readonly Words Checking = new("Checking…", "Ověřuje se…");
    public static readonly Words Remove = new("Remove", "Odebrat");
    public static readonly Words NotAnAddress = new(
        "That is not an address: a host name or an IP address.",
        "To není adresa: název nebo IP adresa.");
    public static readonly Words AddressNotKept = new(
        "In use, but it could not be written to the data directory: it is lost on a restart.",
        "Používá se, ale nepodařilo se ji zapsat do datového adresáře: po restartu se ztratí.");
    public static readonly Words AddressRemovedNone = new("Removed. There is no address now.", "Odebráno. Teď není žádná adresa.");
    public static readonly Words AddressRemovedConfiguration = new(
        "Removed. The address from the plugin's configuration is in use again.",
        "Odebráno. Znovu se používá adresa z konfigurace pluginu.");
    public static readonly Words Network = new("Network", "Síť");
    public static readonly Words Search = new("Search", "Hledat");
    public static readonly Words Searching = new("Searching {0}…", "Prohledává se {0}…");
    public static readonly Words Found = new("Found {0}.", "Nalezeno: {0}.");
    public static readonly Words Use = new("Use", "Použít");
    public static readonly Words BadNetwork = new(
        "Type a private network such as 192.168.1.0/24, no larger than a /22.",
        "Zadejte soukromou síť, například 192.168.1.0/24, nejvýš /22.");
    public static readonly Words RecordingHeading = new("Recording for testers", "Záznam pro testery");
    public static readonly Words StartRecording = new("Start recording", "Spustit záznam");
    public static readonly Words StopRecording = new("Stop", "Zastavit");
    public static readonly Words Recording = new("Recording: {0} exchanges so far, until {1}.", "Nahrává se: zatím {0} výměn, do {1}.");
    public static readonly Words Recorded = new("{0} exchanges recorded.", "Zaznamenáno výměn: {0}.");
    public static readonly Words Download = new("Download", "Stáhnout");
    public static readonly Words RecordingIntro = new(
        "Records every exchange with the device, as sent and as received, for {0} minutes, while Gleanvolt runs as usual. "
        + "Download it and attach it to a GitHub issue: it is how a device nobody here has is verified. It holds the "
        + "device's answers and no password.",
        "Zaznamená každou výměnu se zařízením, jak byla odeslána a přijata, po dobu {0} minut, zatímco Gleanvolt běží jako "
        + "obvykle. Stáhněte ho a přiložte k issue na GitHubu: tak se ověřuje zařízení, které tu nikdo nemá. Obsahuje "
        + "odpovědi zařízení a žádné heslo.");

    // The register snapshot.
    public static readonly Words SnapshotHeading = new("Register snapshot", "Snímek registrů");
    public static readonly Words SnapshotIntro = new(
        "Every register the plugin reads, as the device holds them now, with the serial number cut to its model prefix. "
        + "Attach it to a GitHub issue to show a device nobody here has.",
        "Všechny registry, které plugin čte, jak je zařízení právě má, se sériovým číslem zkráceným na předponu modelu. "
        + "Přiložte ho k issue na GitHubu a ukažte tak zařízení, které tu nikdo nemá.");
    public static readonly Words SnapshotDownload = new("Download a snapshot", "Stáhnout snímek");
}
