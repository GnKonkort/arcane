using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Systems;
using Content.Shared.Atmos;
using Content.Shared.Buckle;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Ways out. A served prisoner leaves through an open door or a turnstile, and after a while of shouting it works on the
/// lock. A breach, vacuum, or fire makes everybody try the same at once. Somebody on the run does it to every locked door.
/// </summary>
public sealed partial class StationVisitorPrisonSystem
{
    private const float EscapeReach = 60f;
    private const float DoorReach = 25f;
    private const float PushRange = 0.35f;
    private static readonly TimeSpan OverduePatience = TimeSpan.FromSeconds(100);
    private static readonly TimeSpan PushTime = TimeSpan.FromSeconds(4);
    private static readonly SoundSpecifier LockSound = new SoundPathSpecifier("/Audio/Machines/airlock_creaking.ogg");
    private static readonly (Vector2i Offset, AtmosDirection Side)[] Ways =
    [
        (new(0, 1), AtmosDirection.North),
        (new(0, -1), AtmosDirection.South),
        (new(1, 0), AtmosDirection.East),
        (new(-1, 0), AtmosDirection.West),
    ];

    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedDoorSystem _doors = default!;

    public bool WantsEscape(EntityUid uid)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner) || IsCuffed(uid))
            return false;

        if (prisoner.Escape != PrisonEscape.None)
            return true;

        if (_timing.CurTime < prisoner.NextEscape)
            return false;

        // On the run, only a locked door in the way is worth stopping for.
        if (prisoner.Fugitive)
            return _drives.IsBlocked(uid, VisitorDrive.Leave);

        return _monitors.TryGetZone(prisoner.Monitor, out var zone)
            && (prisoner.ServedAt != null || zone.Hazard || zone.Breach && prisoner.Perma)
            && IsInside(zone, Transform(uid).Coordinates, false);
    }

    public bool FindEscape(EntityUid uid)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner) || !TryComp<StationVisitorComponent>(uid, out _))
            return false;

        EndEscape(uid, prisoner);
        prisoner.NextEscape = _timing.CurTime + TimeSpan.FromSeconds(4);
        var gridUid = Transform(uid).GridUid;
        if (!TryComp<MapGridComponent>(gridUid, out var grid) || _paths.GetReach(uid, EscapeReach) is not { } reach)
            return false;

        var map = new Entity<MapGridComponent>(gridUid.Value, grid);
        if (!prisoner.Fugitive && _monitors.TryGetZone(prisoner.Monitor, out var zone))
        {
            if (TryFindOpenWay(reach, zone, map, out var spot))
            {
                prisoner.Escape = PrisonEscape.Walk;
                _visitors.SetMoveTarget(uid, spot);
                return true;
            }

            if (prisoner.ServedAt != null && TryFindTurnstile(uid, prisoner, reach, zone, map))
            {
                GoToExit(uid, prisoner, map, PrisonEscape.Push);
                return true;
            }

            // First it waits for somebody to open.
            if (!zone.Hazard && !zone.Breach && (prisoner.ServedAt is not { } served || _timing.CurTime - served < OverduePatience))
                return false;
        }

        if (!TryFindLock(uid, prisoner, reach, map))
        {
            prisoner.NextEscape = _timing.CurTime + TimeSpan.FromSeconds(20);
            return false;
        }

        GoToExit(uid, prisoner, map, PrisonEscape.Force);
        return true;
    }

    public VisitorStep EscapeStep(EntityUid uid)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return VisitorStep.Failed;

        switch (prisoner.Escape)
        {
            case PrisonEscape.Walk:
                return GetOut((uid, prisoner, visitor));
            case PrisonEscape.Push:
                return Push((uid, prisoner, visitor));
            case PrisonEscape.Force:
                return Force((uid, prisoner, visitor));
            default:
                return VisitorStep.Failed;
        }
    }

    public void StopEscape(EntityUid uid, bool failed)
    {
        if (TryComp<PrisonerComponent>(uid, out var prisoner))
            EndEscape(uid, prisoner);
    }

    private void EndEscape(EntityUid uid, PrisonerComponent prisoner)
    {
        if (prisoner.Escape == PrisonEscape.Push)
            _steering.Unregister(uid);
        prisoner.Escape = PrisonEscape.None;
        prisoner.Exit = null;
        prisoner.WorkUntil = null;
    }

    private void GoToExit(EntityUid uid, PrisonerComponent prisoner, Entity<MapGridComponent> grid, PrisonEscape how)
    {
        prisoner.Escape = how;
        _visitors.SetMoveTarget(uid, _maps.GridTileToLocal(grid, grid, prisoner.Stand));
    }

    /// <summary>
    /// The visitor stands outside now, and why it was locked up decides what comes next.
    /// </summary>
    private VisitorStep GetOut(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, _) = ent;
        EndEscape(uid, prisoner);
        prisoner.NextEscape = _timing.CurTime + TimeSpan.FromSeconds(2);
        if (prisoner.Fugitive)
        {
            _drives.Unblock(uid, VisitorDrive.Leave);
            return VisitorStep.Done;
        }

        if (_monitors.TryGetZone(prisoner.Monitor, out var zone) && IsInside(zone, Transform(uid).Coordinates, false))
            return VisitorStep.Done;

        // The next check lets it go or raises the alarm. A plan must not be torn down from inside itself.
        prisoner.OutsideSince = _timing.CurTime - GuardedTime - CheckTime;
        return VisitorStep.Done;
    }

    /// <summary>
    /// Goes straight on, because ordinary paths do not lead through turnstiles and doors close again quickly.
    /// </summary>
    private VisitorStep Push(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, visitor) = ent;
        var xform = Transform(uid);
        if (prisoner.Exit is not { } exit || TerminatingOrDeleted(exit) || !TryComp<MapGridComponent>(xform.GridUid, out var grid))
            return VisitorStep.Failed;

        var goal = _maps.GridTileToLocal(xform.GridUid.Value, grid, prisoner.Out);
        if (_transform.InRange(xform.Coordinates, goal, PushRange + 0.1f))
            return GetOut(ent);

        if (prisoner.WorkUntil is not { } until)
        {
            _visitors.StandUp((uid, visitor));
            prisoner.WorkUntil = _timing.CurTime + PushTime;
            return VisitorStep.Running;
        }

        if (_timing.CurTime >= until)
        {
            // The steering shies away from the frame. Somebody let through is not stopped by that.
            if (TryComp<DoorComponent>(exit, out var door) && door.State != DoorState.Open)
                return VisitorStep.Failed;

            _steering.Unregister(uid);
            _transform.SetCoordinates(uid, goal);
            _debug.LogAction(uid, "prison-push", exit, "moved");
            return GetOut(ent);
        }

        if (TryComp<NPCSteeringComponent>(uid, out var steering) && steering.Coordinates.Equals(goal))
            return VisitorStep.Running;

        steering = _steering.Register(uid, goal);
        steering.Range = PushRange;
        steering.DirectMove = true;
        return VisitorStep.Running;
    }

    private VisitorStep Force(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, _) = ent;
        if (prisoner.Exit is not { } exit || !TryComp<DoorComponent>(exit, out var door))
            return VisitorStep.Failed;

        var now = _timing.CurTime;
        var hurry = prisoner.Fugitive
            || _monitors.TryGetZone(prisoner.Monitor, out var zone) && (zone.Hazard || zone.Breach);
        if (prisoner.WorkUntil is not { } until)
        {
            prisoner.WorkUntil = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 35f) * (hurry ? 0.6f : 1f));
            prisoner.NextNoise = now;
            _debug.LogAction(uid, "prison-lock", exit);
            return VisitorStep.Running;
        }

        if (door.State is DoorState.Open or DoorState.Opening)
            return GoThrough(prisoner);

        if (_doors.IsBolted(exit) || door.State == DoorState.Welded)
            return VisitorStep.Failed;

        if (now >= prisoner.NextNoise)
        {
            prisoner.NextNoise = now + TimeSpan.FromSeconds(_random.NextFloat(5f, 8f));
            _audio.PlayPvs(LockSound, exit, AudioParams.Default.WithVolume(-4f).WithVariation(0.15f));
            _persona.Gesture(uid, "jail-lock");
        }

        if (now < until)
            return VisitorStep.Running;

        if (!_random.Prob(hurry ? 0.7f : 0.45f))
        {
            _debug.LogAction(uid, "prison-lock", exit, "failed");
            _speech.Answer(uid, "jail-lock-failed");
            EndEscape(uid, prisoner);
            prisoner.NextEscape = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 45f) * (hurry ? 0.5f : 1f));
            return VisitorStep.Done;
        }

        _debug.LogAction(uid, "prison-lock", exit, "open");
        _doors.StartOpening(exit, door);
        return GoThrough(prisoner);
    }

    private static VisitorStep GoThrough(PrisonerComponent prisoner)
    {
        if (prisoner.Exit is { } exit)
            prisoner.Opened.Add(exit);
        prisoner.Escape = PrisonEscape.Push;
        prisoner.WorkUntil = null;
        return VisitorStep.Running;
    }

    /// <summary>
    /// The nearest floor outside that can be walked to. It lies a few steps off, so nobody stops in the doorway.
    /// </summary>
    private bool TryFindOpenWay(PathReach reach, PrisonZone zone, Entity<MapGridComponent> grid, out EntityCoordinates spot)
    {
        spot = default;
        var near = float.MaxValue;
        var outside = new List<(PathPoly Poly, float Cost)>();
        foreach (var (poly, cost) in reach.Cost)
        {
            if (!poly.Data.IsFreeSpace || zone.Tiles.Contains(_maps.TileIndicesFor(grid, grid, poly.Coordinates)))
                continue;

            outside.Add((poly, cost));
            near = Math.Min(near, cost);
        }

        if (outside.Count == 0)
            return false;

        var best = float.MaxValue;
        foreach (var (poly, cost) in outside)
        {
            var miss = Math.Abs(cost - near - 4f);
            if (miss >= best)
                continue;

            best = miss;
            spot = poly.Coordinates;
        }

        return true;
    }

    private bool TryFindTurnstile(EntityUid uid, PrisonerComponent prisoner, PathReach reach, PrisonZone zone, Entity<MapGridComponent> grid)
    {
        foreach (var exit in zone.Exits)
        {
            if (!HasComp<TurnstileComponent>(exit) || TerminatingOrDeleted(exit) || !_access.IsAllowed(uid, exit))
                continue;

            // It lets people through only the way it faces.
            var tile = _maps.TileIndicesFor(grid, grid, Transform(exit).Coordinates);
            var way = Transform(exit).LocalRotation.GetCardinalDir().ToIntVec();
            if (!zone.Tiles.Contains(tile - way)
                || !_paths.CanReach(reach, _maps.GridTileToLocal(grid, grid, tile - way))
                || _monitors.IsTileBlocked(grid, tile + way, false, out _))
                continue;

            prisoner.Exit = exit;
            prisoner.Stand = tile - way;
            prisoner.Out = tile + way;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The nearest closed door with this side reachable and the other side not.
    /// </summary>
    private bool TryFindLock(EntityUid uid, PrisonerComponent prisoner, PathReach reach, Entity<MapGridComponent> grid)
    {
        var here = _transform.WithEntityId(Transform(uid).Coordinates, grid).Position;
        var goal = CompOrNull<StationVisitorComponent>(uid)?.LeaveGoal is { } leave && _transform.GetGrid(leave) == grid.Owner
            ? _transform.WithEntityId(leave, grid).Position
            : (System.Numerics.Vector2?) null;
        var best = float.MaxValue;
        foreach (var door in _lookup.GetEntitiesInRange<DoorComponent>(Transform(uid).Coordinates, DoorReach))
        {
            if (door.Comp.State is not (DoorState.Closed or DoorState.Denying)
                || Transform(door).GridUid != grid.Owner
                || HasComp<FirelockComponent>(door)
                || prisoner.Opened.Contains(door)
                || _doors.IsBolted(door))
                continue;

            var tile = _maps.TileIndicesFor(grid, grid, Transform(door).Coordinates);
            foreach (var (stand, beyond) in Passages(grid, door, tile))
            {
                var place = _maps.GridTileToLocal(grid, grid, stand);
                var distance = (place.Position - here).Length();

                // On the run, the door that leads towards the exit is worth a longer walk.
                if (goal is { } target)
                    distance = distance * 0.5f + (_maps.GridTileToLocal(grid, grid, beyond).Position - target).Length();
                if (distance >= best
                    || !_paths.CanReach(reach, place)
                    || _paths.CanReach(reach, _maps.GridTileToLocal(grid, grid, beyond)))
                    continue;

                best = distance;
                prisoner.Exit = door;
                prisoner.Stand = stand;
                prisoner.Out = beyond;
            }
        }

        return best < float.MaxValue;
    }

    /// <summary>
    /// Both ways through a door. A windoor stands on the edge of its tile, and an airlock fills the whole tile.
    /// </summary>
    private List<(Vector2i Stand, Vector2i Out)> Passages(Entity<MapGridComponent> grid, EntityUid door, Vector2i tile)
    {
        var passages = new List<(Vector2i, Vector2i)>();
        var thin = TryComp<Content.Server.Atmos.Components.AirtightComponent>(door, out var airtight) && airtight.AirBlockedDirection != AtmosDirection.All;
        foreach (var (offset, side) in Ways)
        {
            if (thin)
            {
                if ((airtight!.AirBlockedDirection & side) == 0x0)
                    continue;

                Add(tile, tile + offset);
                Add(tile + offset, tile);
            }
            else
            {
                Add(tile - offset, tile + offset);
            }
        }

        return passages;

        void Add(Vector2i stand, Vector2i beyond)
        {
            if (!_monitors.IsTileBlocked(grid, stand, false, out _) && !_monitors.IsTileBlocked(grid, beyond, false, out var next))
                passages.Add((stand, beyond));
        }
    }
}
