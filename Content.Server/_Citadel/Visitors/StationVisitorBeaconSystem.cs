using Content.Server._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Pinpointer;
using Content.Shared.Station;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Sends visitors to beacons whose purpose matches what they need, and remembers a beacon that did not help.
/// </summary>
public sealed partial class StationVisitorBeaconSystem : EntitySystem
{
    private static readonly TimeSpan HelpWait = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AvoidTime = TimeSpan.FromMinutes(5);
    private const float ArriveRange = 2.2f;
    private const float HelpRange = 8f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly IngestionSystem _ingest = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ConfigurableNavMapBeaconComponent, ComponentStartup>(OnBeaconStartup);
        Subs.BuiEvents<ConfigurableNavMapBeaconComponent>(NavMapBeaconUiKey.Key, subs =>
        {
            subs.Event<StationVisitorBeaconPurposeMessage>(OnPurpose);
        });
    }

    private void OnBeaconStartup(Entity<ConfigurableNavMapBeaconComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<StationVisitorBeaconComponent>(ent);
    }

    private void OnPurpose(Entity<ConfigurableNavMapBeaconComponent> ent, ref StationVisitorBeaconPurposeMessage args)
    {
        if (!Enum.IsDefined(args.Purpose))
            return;

        var beacon = EnsureComp<StationVisitorBeaconComponent>(ent);
        if (beacon.Purpose == args.Purpose)
            return;

        beacon.Purpose = args.Purpose;
        Dirty(ent.Owner, beacon);
    }

    public bool IsOnTrip(EntityUid visitor)
    {
        return TryComp<StationVisitorBeaconTripComponent>(visitor, out var trip) && trip.Beacon != null;
    }

    public bool IsAvoided(EntityUid visitor, EntityUid beacon)
    {
        return TryComp<StationVisitorBeaconTripComponent>(visitor, out var trip)
            && trip.AvoidUntil.TryGetValue(beacon, out var until)
            && until > _timing.CurTime;
    }

    public bool WantsBeaconBranch(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving || visitor.FollowTarget != null)
            return false;

        if (IsOnTrip(uid))
            return true;

        return TryChoosePurpose(uid, visitor, out _);
    }

    private bool TryHelp(EntityUid uid, StationVisitorComponent visitor, StationVisitorBeaconTripComponent trip, TransformComponent xform, EntityUid beacon)
    {
        switch (trip.Purpose)
        {
            case StationVisitorBeaconPurpose.Cafeteria:
                return TryEatNearby(uid, drink: false);
            case StationVisitorBeaconPurpose.Bar:
                return TryEatNearby(uid, drink: true);
            case StationVisitorBeaconPurpose.Library:
                return TryReadNearby(uid, visitor, xform, beacon);
            case StationVisitorBeaconPurpose.HopDesk:
                return FindHeadOfPersonnel(uid, xform) != null || visitor.Completed;
            case StationVisitorBeaconPurpose.RndDesk:
                return visitor.Completed || HasWantedProduct(uid, visitor);
            case StationVisitorBeaconPurpose.Medical:
                return visitor.Completed
                    || (TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage.Float() < trip.DamageOnArrival - 0.5f);
            default:
                return true;
        }
    }

    private bool TryChoosePurpose(EntityUid uid, StationVisitorComponent visitor, out StationVisitorBeaconPurpose purpose)
    {
        purpose = StationVisitorBeaconPurpose.None;

        if (visitor.Need == StationVisitorNeed.Medicine && !visitor.Completed)
        {
            purpose = StationVisitorBeaconPurpose.Medical;
            return true;
        }

        if (visitor.Task == StationVisitorTask.Write && !visitor.Completed)
        {
            purpose = StationVisitorBeaconPurpose.HopDesk;
            return true;
        }

        if (visitor.Task == StationVisitorTask.Produce && !visitor.Completed)
        {
            purpose = StationVisitorBeaconPurpose.RndDesk;
            return true;
        }

        if (WantsFood(uid))
        {
            purpose = StationVisitorBeaconPurpose.Cafeteria;
            return true;
        }

        if (WantsDrink(uid))
        {
            purpose = StationVisitorBeaconPurpose.Bar;
            return true;
        }

        if (TryComp<StationVisitorSocialComponent>(uid, out var social)
            && (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy)
            && TryComp<StationVisitorMindComponent>(uid, out var mind)
            && _timing.CurTime >= mind.NextReading)
        {
            purpose = StationVisitorBeaconPurpose.Library;
            return true;
        }

        return false;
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
            if (visitorBeacon.Purpose != purpose || !nav.Enabled || beaconXform.MapID != xform.MapID)
                continue;

            if (station != null && _stations.GetOwningStation(other, beaconXform) != station)
                continue;

            if (IsAvoided(uid, other))
                continue;

            var delta = _transform.GetWorldPosition(beaconXform) - _transform.GetWorldPosition(xform);
            var dist = delta.LengthSquared();
            if (dist >= best)
                continue;

            best = dist;
            beacon = other;
            found = true;
        }

        return found;
    }

    private bool TryEatNearby(EntityUid uid, bool drink)
    {
        foreach (var item in _lookup.GetEntitiesInRange<EdibleComponent>(Transform(uid).Coordinates, 2.5f, LookupFlags.Uncontained))
        {
            var isDrink = item.Comp.Edible == IngestionSystem.Drink;
            if (isDrink != drink)
                continue;

            if (!_inventory.TryPickupLoose(uid, item.Owner))
                continue;

            if (_inventory.TryBringToHand(uid, item.Owner) && _ingest.TryIngest(uid, item.Owner))
                return true;
        }

        return false;
    }

    private bool TryReadNearby(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, EntityUid beacon)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        EntityUid? book = FindLooseBook(xform);
        if (book == null)
        {
            if (!TryGetShelf(beacon, out var shelf))
                return false;

            if (!_transform.InRange(uid, shelf, 1.8f))
            {
                Steer(uid, visitor, Transform(uid), Transform(shelf).Coordinates);
                return false;
            }

            book = TakeShelfBook(shelf);
        }

        if (book == null)
            return false;

        if (!_transform.InRange(uid, book.Value, 1.8f))
        {
            Steer(uid, visitor, Transform(uid), Transform(book.Value).Coordinates);
            return false;
        }

        if (!_inventory.IsHolding(uid, book.Value) && !_inventory.TryPickupLoose(uid, book.Value))
            return false;

        mind.Activity = StationVisitorActivity.Reading;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(28);
        mind.NextReading = mind.ActivityUntil + TimeSpan.FromMinutes(2);
        visitor.TravelTarget = null;
        _visitors.SyncVisitor(uid);
        return true;
    }

    private EntityUid? FindLooseBook(TransformComponent xform)
    {
        foreach (var paper in _lookup.GetEntitiesInRange<PaperComponent>(xform.Coordinates, HelpRange, LookupFlags.Uncontained))
        {
            if (HasBookTag(paper.Owner))
                return paper.Owner;
        }

        return null;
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
        var proto = MetaData(item).EntityPrototype;
        if (proto == null)
            return false;

        return proto.ID.Contains("Book", StringComparison.OrdinalIgnoreCase)
            || proto.ID.Contains("book", StringComparison.Ordinal);
    }

    private EntityUid? FindHeadOfPersonnel(EntityUid uid, TransformComponent xform)
    {
        foreach (var person in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(xform.Coordinates, HelpRange))
        {
            if (person.Owner == uid || !_mobState.IsAlive(person.Owner))
                continue;

            if (!_idCard.TryFindIdCard(person.Owner, out var card))
                continue;

            if (card.Comp.JobPrototype == "HeadOfPersonnel")
                return person.Owner;
        }

        return null;
    }

    private bool HasWantedProduct(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.WantedPrototype == null)
            return false;

        return _inventory.TryFind(uid, item => MetaData(item).EntityPrototype?.ID == visitor.WantedPrototype, out _);
    }

    private bool WantsFood(EntityUid uid)
    {
        if (!TryComp<HungerComponent>(uid, out var hunger))
            return false;

        return _hunger.GetHungerThreshold(hunger) is HungerThreshold.Peckish or HungerThreshold.Starving or HungerThreshold.Dead;
    }

    private bool WantsDrink(EntityUid uid)
    {
        if (!TryComp<ThirstComponent>(uid, out var thirst))
            return false;

        return thirst.CurrentThirstThreshold is ThirstThreshold.Thirsty or ThirstThreshold.Parched or ThirstThreshold.Dead;
    }

    /// <summary>
    /// Keeps the current route target until the visitor reaches it, so the route check is not restarted every tick.
    /// </summary>
    private void Steer(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, EntityCoordinates target)
    {
        if (visitor.TravelTarget != null)
        {
            _visitors.SyncVisitor(uid);
            return;
        }

        visitor.TravelTarget = target;
        visitor.RouteReady = false;
        _visitors.SetMoveTarget(uid, target);
    }

    private void ClearTrip(EntityUid uid)
    {
        if (!TryComp<StationVisitorBeaconTripComponent>(uid, out var trip))
            return;

        trip.Beacon = null;
        trip.Purpose = StationVisitorBeaconPurpose.None;
        trip.ArrivedAt = null;
    }
}
