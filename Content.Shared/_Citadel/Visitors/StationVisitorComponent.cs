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

    [DataField]
    public EntityCoordinates? TravelTarget;

    [DataField]
    public TimeSpan NextDestination;

    [DataField]
    public TimeSpan SitUntil;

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
    public EntityCoordinates? SyncedTravel;

    [DataField]
    public bool SyncedLeaving;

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
}
