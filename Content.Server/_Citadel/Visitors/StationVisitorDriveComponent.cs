using Robust.Shared.Map;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Everything a visitor can be busy with. The order of priority lives in <see cref="StationVisitorDriveSystem"/>.
/// </summary>
public enum VisitorDrive : byte
{
    None,
    Traitor,
    Leave,
    Threat,
    Danger,
    Disembark,
    SexWalk,
    Hold,
    Flee,
    WatchLeave,
    Wheelchair,
    Treatment,
    Plasma,
    Meal,
    Rest,
    Dress,
    Clothes,
    Arrival,
    Order,
    Escort,
    Errand,
    Desk,
    Hygiene,
    Visit,
    Talk,
    StepAside,
    Reading,
    Alcohol,
    Relief,
    Grope,
    Graffiti,
    Collect,
    Seat,
    Listen,
    Play,
    HomeLife,
    Room,
    Wander,
    Custody,
    Escape,
    PrisonLife,
    Garden,
    Cook,
    Work,
    Treat,
}

public enum VisitorStep : byte
{
    Running,
    Done,
    Failed,
}

/// <summary>
/// The drive a visitor is acting on now, and the drives that recently failed.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorDriveComponent : Component
{
    [ViewVariables]
    public VisitorDrive Current;

    /// <summary>
    /// The drive the running plan was made for. A plan stops as soon as it differs from <see cref="Current"/>.
    /// </summary>
    [ViewVariables]
    public VisitorDrive Planned;

    [ViewVariables]
    public TimeSpan Since;

    /// <summary>
    /// A way that the need has already worked out for its next trip, as a chain of short walks.
    /// </summary>
    [ViewVariables]
    public List<EntityCoordinates> Route = new();

    [ViewVariables]
    public TimeSpan NextCheck;

    /// <summary>
    /// How many times the same drive has been planned since <see cref="PlansSince"/>, to notice one that goes in circles.
    /// </summary>
    [ViewVariables]
    public int Plans;

    [ViewVariables]
    public TimeSpan PlansSince;

    [ViewVariables]
    public Dictionary<VisitorDrive, TimeSpan> BlockedUntil = new();

    [ViewVariables]
    public Dictionary<VisitorDrive, int> Failures = new();

    /// <summary>
    /// Where the running trip ends. The visitor walks the <see cref="Legs"/> one by one to get there.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates? Goal;

    [ViewVariables]
    public List<VisitorLeg> Legs = new();

    [ViewVariables]
    public bool ViaCorridors;

    /// <summary>
    /// Walks that failed on this trip.
    /// </summary>
    [ViewVariables]
    public HashSet<(EntityUid From, EntityUid To)> Blocked = new();

    [ViewVariables]
    public int Detours;

    [ViewVariables]
    public TimeSpan NextGoalCheck;
}
