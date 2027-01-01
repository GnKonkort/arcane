using Content.Server._Citadel.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Access.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Lock;
using Content.Shared.SmartFridge;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Whitelist;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// A thing and where it lies. No holder means the floor or a table, and the visitor itself means its own hands and bag.
/// </summary>
public readonly record struct PantryItem(EntityUid Item, EntityUid? Holder);

/// <summary>
/// Everything around that a visitor may take and where it may put things back: the floor, tables, crates, fridges,
/// smart fridges, shelves, and plant bags. Nothing that is locked or asks for access.
/// </summary>
public sealed class StationVisitorPantrySystem : EntitySystem
{
    private const float ArmRange = 2.2f;

    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedEntityStorageSystem _closets = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;

    public bool IsReachable(EntityUid uid, PathReach reach, EntityUid thing)
    {
        return _prison.Allows(uid, thing) && _paths.TryFindNear(reach, Transform(thing).Coordinates, 1, out _, out _);
    }

    /// <summary>
    /// Things that fit, the own ones first and then the nearest.
    /// </summary>
    /// <param name="foodOnly">Leaves lockers and shelves alone, as far as somebody only wants to eat.</param>
    public List<PantryItem> Look(EntityUid uid, PathReach reach, float range, Predicate<EntityUid> wanted, bool foodOnly = false)
    {
        var place = Transform(uid).Coordinates;
        var own = new List<PantryItem>();
        foreach (var item in _inventory.EnumerateCarried(uid))
        {
            if (wanted(item))
                own.Add(new PantryItem(item, uid));
        }

        var found = new List<(PantryItem Item, float Distance)>();
        foreach (var item in _lookup.GetEntitiesInRange<ItemComponent>(place, range, LookupFlags.Uncontained))
        {
            if (_needs.IsLoose(item) && wanted(item) && IsReachable(uid, reach, item))
                found.Add((new PantryItem(item, null), Distance(place, item)));
        }

        foreach (var (holder, items) in Holders(uid, reach, range, foodOnly))
        {
            var distance = Distance(place, holder);
            foreach (var item in items)
            {
                if (HasComp<ItemComponent>(item) && wanted(item))
                    found.Add((new PantryItem(item, holder), distance));
            }
        }

        found.Sort((left, right) => left.Distance.CompareTo(right.Distance));
        foreach (var (item, _) in found)
        {
            own.Add(item);
        }

        return own;
    }

    /// <summary>
    /// Where to walk for a thing. Null when it is already on the visitor.
    /// </summary>
    public EntityUid? Place(EntityUid uid, PantryItem item)
    {
        return item.Holder == uid ? null : item.Holder ?? item.Item;
    }

    public bool Exists(EntityUid uid, PantryItem item)
    {
        if (TerminatingOrDeleted(item.Item))
            return false;

        if (item.Holder == uid)
            return _inventory.IsWornOrCarried(uid, item.Item);

        return item.Holder is { } holder
            ? !TerminatingOrDeleted(holder) && Transform(item.Item).ParentUid == holder
            : _needs.IsLoose(item.Item);
    }

    /// <summary>
    /// Takes a thing into a hand, wherever it lies.
    /// </summary>
    public bool TryTake(EntityUid uid, PantryItem item)
    {
        if (!Exists(uid, item))
            return false;

        if (item.Holder == null)
            return _inventory.TryPickupLoose(uid, item.Item) && _inventory.TryBringToHand(uid, item.Item);

        if (item.Holder == uid)
            return _inventory.TryBringToHand(uid, item.Item);

        var holder = item.Holder.Value;
        if (!_transform.InRange(uid, holder, ArmRange) || !CanUse(uid, holder))
            return false;

        // The door is not opened for it: closing it again could lock somebody in.
        if (TryComp<EntityStorageComponent>(holder, out var closet))
        {
            _closets.Remove(item.Item, holder, closet);
            _audio.PlayPvs(closet.OpenSound, holder);
        }
        else if (!_containers.TryRemoveFromContainer(item.Item))
            return false;

        if (_inventory.TryHold(uid, item.Item))
            return true;

        _transform.SetCoordinates(item.Item, Transform(uid).Coordinates);
        return false;
    }

    public bool TryPut(EntityUid uid, EntityUid item, EntityUid holder)
    {
        if (TerminatingOrDeleted(item) || TerminatingOrDeleted(holder) || !_transform.InRange(uid, holder, ArmRange) || !CanStore(uid, item, holder))
            return false;

        if (HasComp<SmartFridgeComponent>(holder))
        {
            _interaction.InteractUsing(uid, item, holder, Transform(holder).Coordinates);
            return Transform(item).ParentUid == holder;
        }

        if (TryComp<StorageComponent>(holder, out var storage))
        {
            _inventory.Free(item);
            if (_storage.Insert(holder, item, out _, user: uid, storageComp: storage))
                return true;
        }
        else
        {
            _inventory.Free(item);
            if (_closets.Insert(item, holder))
            {
                if (TryComp<EntityStorageComponent>(holder, out var closet))
                    _audio.PlayPvs(closet.CloseSound, holder);
                return true;
            }
        }

        _transform.SetCoordinates(item, Transform(uid).Coordinates);
        return false;
    }

    /// <summary>
    /// The best place for the harvest: a smart fridge, then a plant bag, a fridge, and a crate.
    /// </summary>
    public bool TryFindStore(EntityUid uid, PathReach reach, float range, EntityUid item, out EntityUid store)
    {
        store = default;
        var best = float.MaxValue;
        var place = Transform(uid).Coordinates;
        foreach (var (holder, _) in Holders(uid, reach, range, true))
        {
            if (!CanStore(uid, item, holder))
                continue;

            var score = Distance(place, holder) + (HasComp<SmartFridgeComponent>(holder) ? 0f : HasComp<StorageComponent>(holder) ? 6f : Named(holder, "Fridge") || Named(holder, "Freezer") ? 8f : 16f);
            if (score >= best)
                continue;

            best = score;
            store = holder;
        }

        return store.IsValid();
    }

    /// <summary>
    /// The nearest sink with clean water.
    /// </summary>
    public EntityUid? FindSink(EntityUid uid, PathReach reach, float range)
    {
        EntityUid? sink = null;
        var place = Transform(uid).Coordinates;
        var near = float.MaxValue;
        foreach (var thing in _lookup.GetEntitiesInRange<DrainableSolutionComponent>(place, range))
        {
            if (!Transform(thing).Anchored || MetaData(thing).EntityPrototype?.ID.StartsWith("Sink", StringComparison.Ordinal) != true)
                continue;

            var distance = Distance(place, thing);
            if (distance >= near
                || !_solutions.TryGetDrainableSolution(thing.Owner, out _, out var tank)
                || tank.Volume <= 0
                || tank.GetTotalPrototypeQuantity("Water") != tank.Volume
                || !IsReachable(uid, reach, thing))
                continue;

            near = distance;
            sink = thing;
        }

        return sink;
    }

    private bool CanStore(EntityUid uid, EntityUid item, EntityUid holder)
    {
        if (!CanUse(uid, holder))
            return false;

        if (TryComp<SmartFridgeComponent>(holder, out var fridge))
        {
            return _whitelist.CheckBoth(item, fridge.Blacklist, fridge.Whitelist)
                && _containers.TryGetContainer(holder, fridge.Container, out var inside)
                && inside.ContainedEntities.Count < fridge.Capacity;
        }

        return TryComp<StorageComponent>(holder, out var storage)
            ? _storage.CanInsert(holder, item, out _, storage)
            : TryComp<EntityStorageComponent>(holder, out var closet) && !closet.Open && _closets.CanInsert(item, holder, closet);
    }

    private bool CanUse(EntityUid uid, EntityUid holder)
    {
        if (TryComp<LockComponent>(holder, out var padlock) && padlock.Locked || !_access.IsAllowed(uid, holder))
            return false;

        return !TryComp<EntityStorageComponent>(holder, out var closet) || _closets.CanOpen(uid, holder, true, closet);
    }

    private List<(EntityUid Holder, List<EntityUid> Items)> Holders(EntityUid uid, PathReach reach, float range, bool foodOnly)
    {
        var list = new List<(EntityUid, List<EntityUid>)>();
        var place = Transform(uid).Coordinates;
        foreach (var fridge in _lookup.GetEntitiesInRange<SmartFridgeComponent>(place, range))
        {
            if (CanUse(uid, fridge) && IsReachable(uid, reach, fridge) && _containers.TryGetContainer(fridge, fridge.Comp.Container, out var inside))
                list.Add((fridge, new List<EntityUid>(inside.ContainedEntities)));
        }

        // Somebody's backpack on the floor is not a pantry, so a loose bag has to be one for plants.
        foreach (var shelf in _lookup.GetEntitiesInRange<StorageComponent>(place, range, LookupFlags.Uncontained))
        {
            var bag = Named(shelf, "PlantBag");
            if (!bag && (foodOnly || !Transform(shelf).Anchored) || bag && !_needs.IsLoose(shelf))
                continue;

            if (CanUse(uid, shelf) && IsReachable(uid, reach, shelf))
                list.Add((shelf, new List<EntityUid>(shelf.Comp.Container.ContainedEntities)));
        }

        foreach (var closet in _lookup.GetEntitiesInRange<EntityStorageComponent>(place, range, LookupFlags.Uncontained))
        {
            if (closet.Comp.Open || foodOnly && !Named(closet, "Crate") && !Named(closet, "Fridge") && !Named(closet, "Freezer"))
                continue;

            if (CanUse(uid, closet) && IsReachable(uid, reach, closet))
                list.Add((closet, new List<EntityUid>(closet.Comp.Contents.ContainedEntities)));
        }

        return list;
    }

    private bool Named(EntityUid uid, string part)
    {
        return MetaData(uid).EntityPrototype?.ID.Contains(part, StringComparison.Ordinal) == true;
    }

    private float Distance(EntityCoordinates from, EntityUid to)
    {
        return from.TryDistance(EntityManager, Transform(to).Coordinates, out var distance) ? distance : float.MaxValue;
    }
}
