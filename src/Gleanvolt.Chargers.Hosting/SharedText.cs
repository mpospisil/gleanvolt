namespace Gleanvolt.Chargers;

/// <summary>The shared page sections' and statuses' texts, in English and Czech.</summary>
public static class SharedText
{
    // The status line.
    public static readonly Words StatusWaiting = new("Waiting for Gleanvolt to ask.", "Čeká se, až se Gleanvolt zeptá.");
    public static readonly Words StatusReading = new("Reading the charger.", "Nabíječka se čte.");
    public static readonly Words StatusNotReading = new("Not reading the charger.", "Nabíječka se nečte.");
    public static readonly Words NoAddress = new(
        "There is no address for the charger: enter it on this page.",
        "Chybí adresa nabíječky: zadejte ji na této stránce.");
    public static readonly Words Unreachable = new("The charger could not be reached: {0}", "Nabíječka není dostupná: {0}");

    // Gleanvolt.
    public static readonly Words Gleanvolt = HostText.Gleanvolt;
    public static readonly Words NotConnected = HostText.NotConnected;
    public static readonly Words Range = new("Current range", "Rozsah proudu");
    public static readonly Words Phases = new("Phases", "Fáze");
    public static readonly Words DryRun = new(
        "Gleanvolt is in dry-run: it reads the charger and sends no command.",
        "Gleanvolt je ve zkušebním režimu (dry-run): nabíječku čte a neposílá žádné příkazy.");
    public static readonly Words ChargerCan = new("This charger", "Tato nabíječka");
    public static readonly Words CanDo = new("{0}–{1} A, {2} phase(s)", "{0}–{1} A, fáze: {2}");
    public static readonly Words TokenFromConfiguration = HostText.TokenFromConfiguration;
    public static readonly Words TokenFromPairing = HostText.TokenFromPairing;

    // The waiting view, until the owner accepts the plugin in Gleanvolt (#459).
    public static readonly Words PairingSearching = HostText.PairingSearching;
    public static readonly Words PairingWaiting = HostText.PairingWaiting;
    public static readonly Words PairingRejected = HostText.PairingRejected;
    public static readonly Words PairingCode = HostText.PairingCode;
    public static readonly Words PairingAddresses = HostText.PairingAddresses;

    // The reading.
    public static readonly Words Charger = new("The charger", "Nabíječka");
    public static readonly Words State = new("State", "Stav");
    public static readonly Words Power = new("Power", "Výkon");
    public static readonly Words Setpoint = new("Current setpoint", "Nastavený proud");
    public static readonly Words Allowed = new("Charging allowed", "Nabíjení povoleno");
    public static readonly Words Read = HostText.Read;
    public static readonly Words NotSaid = HostText.NotSaid;
    public static readonly Words Yes = HostText.Yes;
    public static readonly Words No = HostText.No;
    public static readonly Words NoReadingYet = HostText.NoReadingYet;

    // The address and the search, for the plugin's own sections (#459, #461).
    public static readonly Words AddressHeading = new("The charger's address", "Adresa nabíječky");
    public static readonly Words Address = DeviceText.Address;
    public static readonly Words Port = DeviceText.Port;
    public static readonly Words NotAPort = DeviceText.NotAPort;
    public static readonly Words AddressNotSet = DeviceText.AddressNotSet;
    public static readonly Words SourcePage = DeviceText.SourcePage;
    public static readonly Words SourceConfiguration = DeviceText.SourceConfiguration;
    public static readonly Words SourceNone = DeviceText.SourceNone;
    public static readonly Words SaveAndCheck = DeviceText.SaveAndCheck;
    public static readonly Words Checking = DeviceText.Checking;
    public static readonly Words Remove = DeviceText.Remove;
    public static readonly Words NotAnAddress = DeviceText.NotAnAddress;
    public static readonly Words AddressAccepted = new("Saved. The charger answers: {0}", "Uloženo. Nabíječka odpovídá: {0}");
    public static readonly Words AddressNotChecked = new(
        "Saved, but the charger did not answer: {0}",
        "Uloženo, ale nabíječka neodpověděla: {0}");
    public static readonly Words AddressNotKept = DeviceText.AddressNotKept;
    public static readonly Words AddressRemovedNone = DeviceText.AddressRemovedNone;
    public static readonly Words AddressRemovedConfiguration = DeviceText.AddressRemovedConfiguration;

    // The search.
    public static readonly Words SearchHeading = new("Find the charger", "Najít nabíječku");
    public static readonly Words SearchIntro = new(
        "Searches this machine's home network for the charger. A /24 takes up to a minute.",
        "Prohledá domácí síť tohoto počítače a najde nabíječku. Síť /24 trvá až minutu.");
    public static readonly Words Network = DeviceText.Network;
    public static readonly Words Search = DeviceText.Search;
    public static readonly Words Searching = DeviceText.Searching;
    public static readonly Words Found = DeviceText.Found;
    public static readonly Words FoundNothing = new(
        "Nothing answered as this charger. Is its local interface switched on?",
        "Nic neodpovědělo jako tato nabíječka. Je zapnuté její místní rozhraní?");
    public static readonly Words Use = DeviceText.Use;
    public static readonly Words BadNetwork = DeviceText.BadNetwork;

    // The recording.
    public static readonly Words RecordingHeading = DeviceText.RecordingHeading;
    public static readonly Words RecordingIntro = DeviceText.RecordingIntro;
    public static readonly Words StartRecording = DeviceText.StartRecording;
    public static readonly Words StopRecording = DeviceText.StopRecording;
    public static readonly Words Recording = DeviceText.Recording;
    public static readonly Words Recorded = DeviceText.Recorded;
    public static readonly Words Download = DeviceText.Download;
}
