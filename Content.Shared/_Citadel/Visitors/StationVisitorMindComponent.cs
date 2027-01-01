using Robust.Shared.Map;

namespace Content.Shared._Citadel.Visitors;

public enum StationVisitorActivity : byte
{
    None,
    Reading,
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

    /// <summary>
    /// The visitor runs or hides until this time. It is moved on while the danger is near.
    /// </summary>
    [DataField]
    public TimeSpan PanicUntil;

    [DataField]
    public bool Panicked;

    /// <summary>
    /// When the visitor noticed the danger itself for the last time.
    /// </summary>
    [DataField]
    public TimeSpan ThreatSeen;

    /// <summary>
    /// The chosen hiding place.
    /// </summary>
    [DataField]
    public EntityCoordinates? Shelter;

    [DataField]
    public TimeSpan NextShelter;

    [DataField]
    public TimeSpan NextHideGesture;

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
}
