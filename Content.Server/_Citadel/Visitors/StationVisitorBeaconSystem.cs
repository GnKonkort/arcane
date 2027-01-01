using Content.Server._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Damage.Components;
using Content.Shared.Examine;
using Content.Shared.Paper;
using Content.Shared.Pinpointer;
using Content.Shared.Station;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Sends visitors to beacons whose purpose matches what they need, and remembers a beacon that did not help.
/// </summary>
public sealed partial class StationVisitorBeaconSystem : EntitySystem
{
    private static readonly TimeSpan HelpWait = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AvoidTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MealWait = TimeSpan.FromSeconds(75);
    private const float HelpRange = 8f;

    // A beacon with an explicit purpose wins over one that only has a matching default name.
    private const float UnnamedPenalty = 1_000_000f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private static readonly StationVisitorBeaconPurpose[] NamedPlaces =
    [
        StationVisitorBeaconPurpose.Bar,
        StationVisitorBeaconPurpose.Cafeteria,
        StationVisitorBeaconPurpose.Library,
        StationVisitorBeaconPurpose.Dorm,
        StationVisitorBeaconPurpose.Medical,
        StationVisitorBeaconPurpose.Corridor,
    ];

    private static readonly string[] OldWanderTexts =
    [
        "station-beacon-service",
        "station-beacon-kitchen",
        "station-beacon-bar",
        "station-beacon-botany",
        "station-beacon-janitor",
        "station-beacon-library",
        "station-beacon-chapel",
        "station-beacon-theater",
        "station-beacon-dorms",
    ];

    public override void Initialize()
    {
        SubscribeLocalEvent<ConfigurableNavMapBeaconComponent, ComponentStartup>(OnBeaconStartup);
        SubscribeLocalEvent<StationVisitorBeaconComponent, MapInitEvent>(OnBeaconMapInit);
        Subs.BuiEvents<ConfigurableNavMapBeaconComponent>(NavMapBeaconUiKey.Key, subs =>
        {
            subs.Event<StationVisitorBeaconPurposeMessage>(OnPurpose);
        });
    }

    private void OnBeaconStartup(Entity<ConfigurableNavMapBeaconComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<StationVisitorBeaconComponent>(ent);
    }

    private void OnBeaconMapInit(Entity<StationVisitorBeaconComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Secondary || ent.Comp.Purpose != StationVisitorBeaconPurpose.None || !IsOldWanderBeacon(ent))
            return;

        ent.Comp.Purpose = StationVisitorBeaconPurpose.Service;
        Dirty(ent);
    }

    /// <summary>
    /// Places a visitor may drop by without a reason. Corridor beacons are picked separately.
    /// </summary>
    public bool IsWanderDestination(EntityUid beacon)
    {
        return TryComp<StationVisitorBeaconComponent>(beacon, out var purpose)
            && !purpose.Secondary
            && purpose.Purpose is StationVisitorBeaconPurpose.Service
                or StationVisitorBeaconPurpose.Cafeteria
                or StationVisitorBeaconPurpose.Bar
                or StationVisitorBeaconPurpose.Library
                or StationVisitorBeaconPurpose.Dorm;
    }

    private bool IsOldWanderBeacon(EntityUid beacon)
    {
        if (TryComp<NavMapBeaconComponent>(beacon, out var nav)
            && nav.DefaultText != null
            && OldWanderTexts.Contains(nav.DefaultText.Value))
            return true;

        var proto = MetaData(beacon).EntityPrototype;
        return proto != null && HasParent(proto, "DefaultStationBeaconService");
    }

    private bool HasParent(EntityPrototype proto, string parent)
    {
        if (proto.ID == parent)
            return true;

        if (proto.Parents == null)
            return false;

        foreach (var id in proto.Parents)
        {
            if (id == parent)
                return true;

            if (_proto.TryIndex(id, out EntityPrototype? next) && HasParent(next, parent))
                return true;
        }

        return false;
    }

    private void OnPurpose(Entity<ConfigurableNavMapBeaconComponent> ent, ref StationVisitorBeaconPurposeMessage args)
    {
        if (!Enum.IsDefined(args.Purpose))
            return;

        var beacon = EnsureComp<StationVisitorBeaconComponent>(ent);
        if (beacon.Purpose == args.Purpose && beacon.Secondary == args.Secondary)
            return;

        beacon.Purpose = args.Purpose;
        beacon.Secondary = args.Secondary;
        Dirty(ent.Owner, beacon);
    }

    public bool IsAvoided(EntityUid visitor, EntityUid beacon)
    {
        return TryComp<StationVisitorBeaconTripComponent>(visitor, out var trip)
            && trip.AvoidUntil.TryGetValue(beacon, out var until)
            && until > _timing.CurTime;
    }

    public void Avoid(EntityUid visitor, EntityUid beacon)
    {
        EnsureComp<StationVisitorBeaconTripComponent>(visitor).AvoidUntil[beacon] = _timing.CurTime + AvoidTime;
    }

    /// <summary>
    /// Maps made before purposes existed only have default names, so a kitchen beacon there still feeds and a medbay beacon still heals.
    /// </summary>
    private static bool ServesByName(StationVisitorBeaconComponent beacon, NavMapBeaconComponent nav, StationVisitorBeaconPurpose purpose)
    {
        if (beacon.Purpose is not (StationVisitorBeaconPurpose.None or StationVisitorBeaconPurpose.Service))
            return false;

        return nav.DefaultText?.ToString() switch
        {
            "station-beacon-kitchen" => purpose == StationVisitorBeaconPurpose.Cafeteria,
            "station-beacon-bar" => purpose == StationVisitorBeaconPurpose.Bar,
            "station-beacon-library" => purpose == StationVisitorBeaconPurpose.Library,
            "station-beacon-medbay" or "station-beacon-medical" => purpose == StationVisitorBeaconPurpose.Medical,
            _ => false,
        };
    }

    /// <summary>
    /// True when the beacon marks this kind of place. A name asks for the exact default beacon as well.
    /// </summary>
    public bool Serves(EntityUid beacon, StationVisitorBeaconPurpose purpose, string? name = null)
    {
        if (!TryComp<StationVisitorBeaconComponent>(beacon, out var visitorBeacon) || !TryComp<NavMapBeaconComponent>(beacon, out var nav))
            return false;

        if (visitorBeacon.Secondary || name != null && nav.DefaultText?.ToString() != name)
            return false;

        return visitorBeacon.Purpose == purpose || ServesByName(visitorBeacon, nav, purpose);
    }

    /// <summary>
    /// The kind of place around the visitor, told by the nearest marked beacon it can see.
    /// </summary>
    public StationVisitorBeaconPurpose PlaceAt(EntityUid uid, float range)
    {
        var xform = Transform(uid);
        var place = StationVisitorBeaconPurpose.None;
        var best = range;
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var beacon, out var purpose, out var nav, out var beaconXform))
        {
            if (!nav.Enabled
                || purpose.Secondary
                || beaconXform.GridUid != xform.GridUid
                || !xform.Coordinates.TryDistance(EntityManager, beaconXform.Coordinates, out var distance)
                || distance >= best
                || Array.Find(NamedPlaces, kind => purpose.Purpose == kind || ServesByName(purpose, nav, kind)) is not (not StationVisitorBeaconPurpose.None and var found)
                || !_examine.InRangeUnOccluded(uid, beacon, range))
                continue;

            best = distance;
            place = found;
        }

        return place;
    }

    /// <summary>
    /// The nearest beacon that serves this purpose and did not fail recently.
    /// </summary>
    public bool TryFindPlace(EntityUid uid, StationVisitorBeaconPurpose purpose, out EntityUid beacon)
    {
        return TryFindBeacon(uid, Transform(uid), purpose, out beacon);
    }

    private bool TryFindBeacon(EntityUid uid, TransformComponent xform, StationVisitorBeaconPurpose purpose, out EntityUid beacon)
    {
        beacon = default;
        var station = _stations.GetOwningStation(uid, xform);
        var best = float.MaxValue;
        var found = false;
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var other, out var visitorBeacon, out var nav, out var beaconXform))
        {
            if (visitorBeacon.Secondary)
                continue;

            var named = visitorBeacon.Purpose == purpose;
            if (!named && !ServesByName(visitorBeacon, nav, purpose) || !nav.Enabled || beaconXform.MapID != xform.MapID)
                continue;

            if (station != null && _stations.GetOwningStation(other, beaconXform) != station)
                continue;

            if (IsAvoided(uid, other))
                continue;

            var delta = _transform.GetWorldPosition(beaconXform) - _transform.GetWorldPosition(xform);
            var dist = delta.LengthSquared();
            if (!named)
                dist += UnnamedPenalty;
            if (dist >= best)
                continue;

            best = dist;
            beacon = other;
            found = true;
        }

        return found;
    }

    private EntityUid? FindLooseBook(TransformComponent xform)
    {
        EntityUid? book = null;
        var best = float.MaxValue;
        foreach (var paper in _lookup.GetEntitiesInRange<PaperComponent>(xform.Coordinates, HelpRange, LookupFlags.Uncontained))
        {
            if (!HasBookTag(paper.Owner)
                || !xform.Coordinates.TryDistance(EntityManager, Transform(paper).Coordinates, out var distance)
                || distance >= best)
                continue;

            best = distance;
            book = paper.Owner;
        }

        return book;
    }

    private bool TryGetShelf(EntityUid beacon, out EntityUid shelf)
    {
        shelf = default;
        foreach (var other in _lookup.GetEntitiesInRange<Content.Shared.Storage.StorageComponent>(Transform(beacon).Coordinates, HelpRange))
        {
            foreach (var item in other.Comp.Container.ContainedEntities)
            {
                if (!HasBookTag(item))
                    continue;

                shelf = other.Owner;
                return true;
            }
        }

        return false;
    }

    private EntityUid? TakeShelfBook(EntityUid shelf)
    {
        if (!TryComp<Content.Shared.Storage.StorageComponent>(shelf, out var storage))
            return null;

        foreach (var item in storage.Container.ContainedEntities)
        {
            if (!HasBookTag(item))
                continue;

            if (!_containers.Remove(item, storage.Container))
                continue;

            return item;
        }

        return null;
    }

    private bool HasBookTag(EntityUid item)
    {
        // A bookshelf has the word in its name as well.
        var proto = MetaData(item).EntityPrototype;
        if (proto == null || !HasComp<Content.Shared.Item.ItemComponent>(item))
            return false;

        return proto.ID.Contains("Book", StringComparison.OrdinalIgnoreCase)
            || proto.ID.Contains("book", StringComparison.Ordinal);
    }
}
