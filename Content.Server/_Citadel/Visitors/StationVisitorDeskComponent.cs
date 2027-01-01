using Content.Shared._Citadel.Visitors;
using Robust.Shared.Map;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The business of a visitor at a staffed desk: its place in the queue, whom it talks to, and the paper it brought.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorDeskComponent : Component
{
    [ViewVariables]
    public StationVisitorBeaconPurpose Purpose;

    /// <summary>
    /// The beacon the visitor stands at now.
    /// </summary>
    [ViewVariables]
    public EntityUid? Beacon;

    [ViewVariables]
    public VisitorDeskStage Stage;

    [ViewVariables]
    public TimeSpan Joined;

    /// <summary>
    /// When the visitor was last seen in the queue. A short absence, such as a talk, keeps the place.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastHere;

    /// <summary>
    /// When the visitor got to the desk itself.
    /// </summary>
    [ViewVariables]
    public TimeSpan? FrontSince;

    [ViewVariables]
    public TimeSpan NextCall;

    [ViewVariables]
    public TimeSpan NextLook;

    /// <summary>
    /// The end of the current stage.
    /// </summary>
    [ViewVariables]
    public TimeSpan StageUntil;

    /// <summary>
    /// The visitor gave up and will not come back before this.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextTry;

    [ViewVariables]
    public EntityUid? Clerk;

    /// <summary>
    /// The number of the paper.
    /// </summary>
    [ViewVariables]
    public string? Number;

    [ViewVariables]
    public EntityUid? Paper;

    [ViewVariables]
    public bool NeedsRewrite;

    [ViewVariables]
    public bool Praised;

    /// <summary>
    /// The clerk called this visitor out of turn.
    /// </summary>
    [ViewVariables]
    public bool Called;

    /// <summary>
    /// Where the visitor waits for its paper or leaves the desk free. It is out of the queue there.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates? Aside;

    [ViewVariables]
    public int Refusals;
}

public enum VisitorDeskStage : byte
{
    None,
    Queue,
    Show,
    Wait,
    Rewrite,

    /// <summary>
    /// The business is over, and the desk has to be cleared for the next one.
    /// </summary>
    Away,
}
