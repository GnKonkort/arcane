using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Shared._Citadel.Visitors;

public enum StationVisitorNeed : byte
{
    Service,
    Production,
    Transport,
    Medicine,
}

public enum StationVisitorTask : byte
{
    Drink,
    Dish,
    Laundry,
    Intimate,
    Write,
    FindItem,
    Produce,
    Escort,
    Implant,
    ReplaceOrgan,
    AttachArm,
    Heal,
    Paperwork,
}

public enum StationVisitorFindKind : byte
{
    Book,
    BoardGame,
    Figurine,
}

/// <summary>
/// A station visitor NPC: random species, sex, and job, with one station need.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class StationVisitorComponent : Component
{
    [DataField, AutoNetworkedField]
    public string JobName = string.Empty;

    [DataField]
    public string JobId = string.Empty;

    [DataField]
    public StationVisitorNeed Need;

    [DataField]
    public StationVisitorTask Task;

    [DataField]
    public StationVisitorFindKind FindKind;

    [DataField]
    public string? WantedPrototype;

    [DataField]
    public string WantedName = string.Empty;

    [DataField]
    public string? OrganSlot;

    [DataField]
    public string? OriginalOrganPrototype;

    [DataField]
    public EntityUid? LaundryItem;

    [DataField]
    public bool LaundryWashed;

    [DataField]
    public int ImplantCount;

    [DataField]
    public bool NeedKnown;

    [DataField]
    public bool Completed;

    [DataField]
    public EntityUid? FollowTarget;

    [DataField]
    public bool Leaving;

    [DataField]
    public bool NeedsWheelchair;

    /// <summary>
    /// The point the visitor walks to right now. On a far trip this is the next corridor beacon and not the end of the trip.
    /// </summary>
    [DataField]
    public EntityCoordinates? TravelTarget;

    /// <summary>
    /// The thing the whole trip leads to, when it can move or disappear on the way.
    /// </summary>
    [DataField]
    public EntityUid? TravelEntity;

    /// <summary>
    /// The way out a leaving visitor has chosen.
    /// </summary>
    [DataField]
    public EntityCoordinates? LeaveGoal;

    [DataField]
    public TimeSpan NextDestination;

    [DataField]
    public TimeSpan SitUntil;

    [ViewVariables]
    public TimeSpan NextSit;

    [DataField]
    public TimeSpan ListenUntil;

    [DataField]
    public TimeSpan NextWheelchairSearch;

    [DataField]
    public TimeSpan NextLeisure;

    [DataField]
    public TimeSpan NextListen;

    [DataField]
    public EntityUid? SyncedFollow;

    [DataField]
    public bool BlackboardReady;

    [DataField]
    public TimeSpan ArrivedAt;

    [DataField]
    public EntityUid? Station;

    [DataField]
    public bool Recalled;

    [DataField]
    public bool Paid;

    [DataField]
    public bool PopularitySettled;

    [DataField]
    public TimeSpan RecallDeadline;

    [DataField]
    public bool RouteReady;

    [DataField]
    public EntityCoordinates? RouteChecked;

    /// <summary>
    /// The place could not be reached. The current drive reads this and gives up on it.
    /// </summary>
    [DataField]
    public bool RouteFailed;

    /// <summary>
    /// No path across grids was found, so the visitor walks straight.
    /// </summary>
    [DataField]
    public bool RouteDirect;

    /// <summary>
    /// The current target is only a point on the way, so passing near it is enough.
    /// </summary>
    [DataField]
    public bool RouteTransit;

    [DataField]
    public EntityUid? WanderGoal;

    /// <summary>
    /// The idle visitor decided to leave, but has not chosen a place yet.
    /// </summary>
    [DataField]
    public bool WanderReady;

    [DataField]
    public EntityUid? CurrentPlace;

    [DataField]
    public EntityUid? PreviousPlace;

    [DataField]
    public bool GlobalWander;

    [DataField]
    public TimeSpan NextGlobalWander;

    /// <summary>
    /// When the visitor may drop by a lodger again.
    /// </summary>
    [DataField]
    public TimeSpan NextVisit;
}
