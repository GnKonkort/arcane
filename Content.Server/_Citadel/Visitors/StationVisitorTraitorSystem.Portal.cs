using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.NPC;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Pinpointer;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The goal of the infiltrator: find a dark place near an escape pod or the solar panels and open a portal there.
/// Maintenance is the second choice, for maps without such beacons. There is only one portal.
/// The walk itself belongs to the drive pyramid, like every other walk of a visitor.
/// </summary>
public sealed partial class StationVisitorTraitorSystem
{
    private const string MaintenanceAccess = "Maintenance";
    private const string MaintenanceTile = "Plating";
    private const int DoorsToTry = 12;
    private const int DoorRadius = 7;
    private const int BeaconRadius = 12;
    private const int SpotDistance = 2;

    /// <summary>
    /// Tiles this much brighter than the darkest one around still count as equally dark.
    /// </summary>
    private const float DarkMargin = 0.1f;

    /// <summary>
    /// Length of one walk on the way to the place.
    /// </summary>
    private const float StopDistance = 10f;
    private const float BreathablePressure = 50f;
    private const float FightRange = 10f;

    /// <summary>
    /// Default names of the beacons in remote corners of a station. Every direction has its own ending.
    /// </summary>
    private static readonly string[] QuietBeacons = ["station-beacon-escape-pod", "station-beacon-solars"];

    private static readonly TimeSpan SearchPause = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PlaceTime = TimeSpan.FromSeconds(8);

    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly NpcCombatGunSystem _guns = default!;
    [Dependency] private readonly NpcInvasionPortalSystem _portals = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    /// <summary>
    /// True when the open fight comes first: the goal is reached, or the exposed traitor has enemies around.
    /// </summary>
    public bool IsFighting(EntityUid uid)
    {
        return TryComp<StationVisitorTraitorComponent>(uid, out var traitor) &&
               traitor is { Revealed: true, Hidden: false } &&
               !_prison.IsPrisoner(uid) &&
               (!traitor.HasGoal ||
                traitor.Exposed && _guns.IsAlert(uid, FightRange) ||
                TryComp<StationVisitorChangelingComponent>(uid, out var ling) && ling.AttackUntil != null);
    }

    public bool FindGoal(EntityUid uid)
    {
        if (TryGetChangeling(uid, out var ling))
            return FindPrey(ling);

        if (!TryComp<StationVisitorTraitorComponent>(uid, out var traitor) ||
            !traitor.HasGoal ||
            _timing.CurTime < traitor.NextSearch ||
            !TryComp<StationVisitorDriveComponent>(uid, out var drive))
            return false;

        traitor.NextSearch = _timing.CurTime + SearchPause;
        if (traitor.Sabotage != SabotageStage.None)
            return FindSabotageSpot((uid, traitor), drive);

        if (_paths.GetReach(uid) is not { } reach || !TryFindPortalSpot((uid, traitor), reach, out var spot, out var near, out var light))
        {
            _debug.LogAction(uid, "traitor-no-spot");
            return false;
        }

        _visitors.SetMoveTarget(uid, spot);
        drive.Route = _paths.GetStops(reach, spot, StopDistance);
        _debug.LogAction(uid, "traitor-goal", near, $"spot={spot} light={light:0.00} walks={drive.Route.Count}");
        return true;
    }

    public VisitorStep GoalStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorTraitorComponent>(uid, out var traitor) || !traitor.HasGoal)
            return VisitorStep.Done;

        if (TryGetChangeling(uid, out var ling))
            return HuntStep(ling);

        if (traitor.Sabotage != SabotageStage.None)
            return SabotageStep((uid, traitor));

        if (traitor.Placing is { } placing)
        {
            if (placing is { Cancelled: false, Completed: false })
                return VisitorStep.Running;

            traitor.Placing = null;
            return placing.Cancelled ? VisitorStep.Failed : VisitorStep.Done;
        }

        if (!_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid, PlaceTime, new NpcPlacePortalDoAfterEvent(), uid)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
            }))
            return VisitorStep.Failed;

        traitor.Placing = FindAction<NpcPlacePortalDoAfterEvent>(uid);
        return traitor.Placing != null ? VisitorStep.Running : VisitorStep.Failed;
    }

    private bool TryGetChangeling(EntityUid uid, out Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        ent = default;
        if (!TryComp<StationVisitorTraitorComponent>(uid, out var traitor) || !TryComp<StationVisitorChangelingComponent>(uid, out var ling))
            return false;

        ent = (uid, traitor, ling);
        return true;
    }

    private Content.Shared.DoAfter.DoAfter? FindAction<T>(EntityUid uid) where T : DoAfterEvent
    {
        return CompOrNull<DoAfterComponent>(uid)?.DoAfters.Values
            .FirstOrDefault(action => action.Args.Event is T && !action.Cancelled && !action.Completed);
    }

    public void StopGoal(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorTraitorComponent>(uid, out var traitor))
            return;

        if (failed)
            _debug.LogAction(uid, "traitor-goal-failed");

        if (traitor.Placing is not { } placing)
            return;

        traitor.Placing = null;
        if (placing is { Cancelled: false, Completed: false })
            _doAfter.Cancel(placing.Id);
    }

    private void OnPortalPlaced(Entity<StationVisitorTraitorComponent> ent, ref NpcPlacePortalDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || !ent.Comp.HasGoal)
            return;

        args.Handled = true;
        ent.Comp.HasGoal = false;
        var portal = _portals.Open(Transform(ent).Coordinates, ent);
        _debug.LogAction(ent, "traitor-portal", portal);
        Expose(ent);
        if (TryComp<HTNComponent>(ent, out var htn))
            _htn.Replan(htn);
    }

    private void OnDamage(Entity<StationVisitorTraitorComponent> ent, ref DamageChangedEvent args)
    {
        // Somebody fights the infiltrator on its way, so hiding makes no sense any more.
        if (!ent.Comp.Revealed || ent.Comp.Exposed || !args.DamageIncreased || args.Origin is not { } origin || origin == ent.Owner)
            return;

        if (!HasComp<MobStateComponent>(origin))
            origin = Transform(origin).ParentUid;

        if (!HasComp<MobStateComponent>(origin))
            return;

        // A changeling expects its victim to fight back, and it bears a few blows before it gives up a mask.
        if (TryComp<StationVisitorChangelingComponent>(ent, out var ling) &&
            (!_mobState.IsAlive(ent) || ling.Prey == origin || ent.Comp.Hidden && GetDamage(ent) < UnmaskDamage))
            return;

        Expose(ent);
    }

    /// <summary>
    /// Picks a dark free tile that the traitor can walk to near a quiet beacon, or behind a maintenance door when no beacon has one.
    /// A place where the walk failed is not tried again until all the others have been.
    /// </summary>
    private bool TryFindPortalSpot(Entity<StationVisitorTraitorComponent> ent, PathReach reach, out EntityCoordinates spot, out EntityUid near, out float light)
    {
        spot = default;
        near = default;
        light = 0f;
        if (Transform(ent).GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var beacons = new List<EntityUid>();
        var beaconQuery = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (beaconQuery.MoveNext(out var uid, out var beacon, out var xform))
        {
            if (xform.GridUid == gridUid && beacon.DefaultText is { } text && QuietBeacons.Any(text.Id.StartsWith))
                beacons.Add(uid);
        }

        var doors = new List<EntityUid>();
        var doorQuery = EntityQueryEnumerator<DoorComponent, AccessReaderComponent, TransformComponent>();
        while (doorQuery.MoveNext(out var uid, out _, out _, out var xform))
        {
            // The access of an airlock usually comes from the electronics inside it.
            if (xform.GridUid == gridUid &&
                _access.GetMainAccessReader(uid, out var reader) &&
                reader.Value.Comp.AccessLists.Any(list => list.Contains(MaintenanceAccess)))
                doors.Add(uid);
        }

        _random.Shuffle(beacons);
        _random.Shuffle(doors);
        var places = beacons.Concat(doors.Take(DoorsToTry)).Where(place => !ent.Comp.TriedPlaces.Contains(place)).ToList();
        if (places.Count == 0)
            ent.Comp.TriedPlaces.Clear();

        foreach (var place in places)
        {
            ent.Comp.TriedPlaces.Add(place);
            var behindDoor = !beacons.Contains(place);
            if (!TryPickDarkTile((gridUid, grid), reach, place, behindDoor ? DoorRadius : BeaconRadius, behindDoor, out var tile, out light))
                continue;

            near = place;
            spot = _maps.GridTileToLocal(gridUid, grid, tile);
            return true;
        }

        return false;
    }

    private bool TryPickDarkTile(Entity<MapGridComponent> grid, PathReach reach, EntityUid near, int radius, bool platingOnly, out Vector2i tile, out float light)
    {
        tile = default;
        light = 0f;
        var center = _maps.LocalToTile(grid, grid, Transform(near).Coordinates);
        var origin = _transform.GetMapCoordinates(near);
        var lights = new List<(MapCoordinates Place, PointLightComponent Light)>();
        var query = EntityQueryEnumerator<PointLightComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var point, out var xform))
        {
            if (!point.Enabled || xform.MapID != origin.MapId)
                continue;

            var place = _transform.GetMapCoordinates(uid, xform);
            if ((place.Position - origin.Position).Length() < point.Radius + radius * 2f)
                lights.Add((place, point));
        }

        var tiles = new List<(Vector2i Tile, float Light)>();
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                var option = center + new Vector2i(x, y);
                if (Math.Max(Math.Abs(x), Math.Abs(y)) >= SpotDistance && IsPortalTile(grid, option, platingOnly) &&
                    _paths.CanReach(reach, _maps.GridTileToLocal(grid, grid, option)))
                    tiles.Add((option, GetLight(_maps.GridTileToWorld(grid, grid, option), lights)));
            }
        }

        if (tiles.Count == 0)
            return false;

        var darkest = tiles.Min(option => option.Light) + DarkMargin;
        (tile, light) = _random.Pick(tiles.Where(option => option.Light <= darkest).ToList());
        return true;
    }

    /// <summary>
    /// How much light from these sources reaches the place. Walls stop light.
    /// </summary>
    private float GetLight(MapCoordinates place, List<(MapCoordinates Place, PointLightComponent Light)> lights)
    {
        var total = 0f;
        foreach (var (source, light) in lights)
        {
            var distance = (source.Position - place.Position).Length();
            if (distance >= light.Radius || !_examine.InRangeUnOccluded(source, place, light.Radius, null))
                continue;

            var part = distance / light.Radius;
            total += light.Energy * (1f - part * part);
        }

        return total;
    }

    private bool IsPortalTile(Entity<MapGridComponent> grid, Vector2i tile, bool platingOnly)
    {
        return _maps.TryGetTileRef(grid, grid, tile, out var tileRef) &&
               !tileRef.Tile.IsEmpty &&
               (!platingOnly || _turf.GetContentTileDefinition(tileRef).ID == MaintenanceTile) &&
               !_turf.IsTileBlocked(tileRef, CollisionGroup.MobMask) &&
               _atmosphere.GetTileMixture(grid.Owner, null, tile) is { Pressure: > BreathablePressure };
    }
}
