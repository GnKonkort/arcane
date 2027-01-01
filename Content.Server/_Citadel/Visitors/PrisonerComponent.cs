namespace Content.Server._Citadel.Visitors;

/// <summary>
/// A visitor kept in a cell or in the permanent brig.
/// </summary>
[RegisterComponent, Access(typeof(StationVisitorPrisonSystem))]
public sealed partial class PrisonerComponent : Component
{
    [ViewVariables]
    public EntityUid Monitor;

    /// <summary>
    /// Kept for the rest of the shift, whatever the card says.
    /// </summary>
    [ViewVariables]
    public bool Perma;

    [ViewVariables]
    public TimeSpan Since;

    /// <summary>
    /// When the term on the card ran out.
    /// </summary>
    [ViewVariables]
    public TimeSpan? ServedAt;

    /// <summary>
    /// Got out without leave and heads for the way off the station.
    /// </summary>
    [ViewVariables]
    public bool Fugitive;

    public TimeSpan? OutsideSince;
    public TimeSpan? StrippedSince;
    public TimeSpan? LostRoomSince;

    public TimeSpan NextCall;
    public TimeSpan NextGrief;
    public Dictionary<EntityUid, TimeSpan> Called = new();

    public PrisonEscape Escape;
    public EntityUid? Exit;

    /// <summary>
    /// Locks already dealt with, so a fugitive does not walk in circles.
    /// </summary>
    public HashSet<EntityUid> Opened = new();
    public Vector2i Stand;
    public Vector2i Out;
    public TimeSpan? WorkUntil;
    public TimeSpan NextNoise;
    public TimeSpan NextEscape;

    public TimeSpan NextLife;
    public TimeSpan? NapUntil;
    public EntityUid? Bed;
}

public enum PrisonEscape : byte
{
    None,

    /// <summary>
    /// The way is open.
    /// </summary>
    Walk,

    /// <summary>
    /// Straight through a turnstile or a door that has just been opened.
    /// </summary>
    Push,

    /// <summary>
    /// Works on the lock.
    /// </summary>
    Force,
}
