using Robust.Shared.Map;

namespace Content.Shared._Citadel.Visitors;

public enum StationVisitorActivity : byte
{
    None,
    WaitingOrder,
    Reading,
    Sheltering,
    SeekingHelp,
    Dressing,
    Arriving,
}

/// <summary>
/// Short memory and current activity for one station visitor.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorMindComponent : Component
{
    [DataField]
    public StationVisitorActivity Activity;

    [DataField]
    public EntityUid? LookTarget;

    [DataField]
    public TimeSpan PauseTravelUntil;

    [DataField]
    public TimeSpan NextLook;

    [DataField]
    public TimeSpan NextReact;

    [DataField]
    public TimeSpan NextComplain;

    [DataField]
    public TimeSpan NextPuddle;

    [DataField]
    public TimeSpan NextCrowd;

    [DataField]
    public TimeSpan NextDangerMove;

    [DataField]
    public TimeSpan AvoidUntil;

    [DataField]
    public EntityUid? Threat;

    [DataField]
    public EntityCoordinates? ThreatPlace;

    [DataField]
    public TimeSpan NextThreatCheck;

    [DataField]
    public TimeSpan NextAmbient;

    [DataField]
    public TimeSpan NextReading;

    [DataField]
    public TimeSpan ActivityUntil;

    [DataField]
    public TimeSpan LastSpoke;

    [DataField]
    public TimeSpan AlertReactUntil;

    [DataField]
    public bool ArrivalNoted;

    [DataField]
    public bool FarewellDone;

    [DataField]
    public string? LastMemory;

    [DataField]
    public Dictionary<string, string> Memories = new();

    [DataField]
    public EntityCoordinates? HelpTarget;
}
