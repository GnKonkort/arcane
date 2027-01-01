using Content.Shared._Citadel.Calls;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// A visitor that was hired for a job and does nothing else until its time is up.
/// </summary>
[RegisterComponent]
public sealed partial class CallWorkerComponent : Component
{
    [ViewVariables]
    public StationCallRole Role;

    [ViewVariables]
    public WorkStage Stage;

    /// <summary>
    /// The guest to feed, the litter to pick up, or the patient.
    /// </summary>
    [ViewVariables]
    public EntityUid? Target;

    /// <summary>
    /// The end of the current move of work.
    /// </summary>
    public TimeSpan? Until;

    /// <summary>
    /// Everybody who has already got a box or a present.
    /// </summary>
    public HashSet<EntityUid> Served = new();

    /// <summary>
    /// Targets that did not work out, and when to try them again.
    /// </summary>
    public Dictionary<EntityUid, TimeSpan> Skipped = new();

    public EntityUid? LastPlace;
    public TimeSpan NextShout;

    /// <summary>
    /// The bed of a paramedic.
    /// </summary>
    [ViewVariables]
    public EntityUid? Bed;
    public TimeSpan Deadline;
    public int Tries;

    /// <summary>
    /// A client of a maid. She stays with them until this time.
    /// </summary>
    [ViewVariables]
    public EntityUid? Client;
    public TimeSpan ClientUntil;
}

/// <summary>
/// Used to work here, died, and goes home through cryosleep as soon as somebody brings it back.
/// </summary>
[RegisterComponent]
public sealed partial class RetiredWorkerComponent : Component;

public enum WorkStage : byte
{
    None,
    Roam,
    Deliver,
    Pick,
    Mop,

    /// <summary>
    /// On the way to a patient.
    /// </summary>
    Reach,
    Carry,
    Treat,
}
