using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access;
using Content.Shared.Atmos;
using Content.Shared.Doors.Components;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What counts as a cell or as the permanent brig. A cell ends at every wall and door, windoors included. The permanent
/// brig goes on through its inner doors and ends where doors with security access and turnstiles begin.
/// </summary>
public sealed partial class PrisonMonitorSystem
{
    private const int CellLimit = 60;
    private const int PermaLimit = 900;
    private const float LowPressure = 30f;
    private static readonly TimeSpan BedTime = TimeSpan.FromSeconds(10);
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";
    private static readonly (Vector2i Offset, AtmosDirection Side, AtmosDirection Back)[] Sides =
    [
        (new(0, 1), AtmosDirection.North, AtmosDirection.South),
        (new(0, -1), AtmosDirection.South, AtmosDirection.North),
        (new(1, 0), AtmosDirection.East, AtmosDirection.West),
        (new(-1, 0), AtmosDirection.West, AtmosDirection.East),
    ];

    private static readonly HashSet<ProtoId<AccessLevelPrototype>> GuardAccess =
        ["Security", "HeadOfSecurity", "Armory", "Brig", "Detective", "GenpopEnter", "GenpopLeave"];

    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    private readonly Dictionary<EntityUid, string> _faults = new();

    private void Check(Entity<PrisonMonitorComponent> ent)
    {
        _faults.Remove(ent);
        if (Scan(ent, out var fault) is { } zone)
        {
            _zones[ent] = zone;
            return;
        }

        _zones.Remove(ent);
        _faults[ent] = fault;
    }

    private PrisonZone? Scan(Entity<PrisonMonitorComponent> ent, out string fault)
    {
        fault = "prison-monitor-unlinked";
        if (ent.Comp.Beacon is not { } beacon || !TryComp<StationVisitorBeaconComponent>(beacon, out var purpose))
            return null;

        fault = "prison-monitor-need-purpose";
        if (purpose.Purpose is not (StationVisitorBeaconPurpose.Cell or StationVisitorBeaconPurpose.PermaBrig))
            return null;

        fault = "prison-monitor-no-grid";
        var xform = Transform(beacon);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return null;

        var perma = purpose.Purpose == StationVisitorBeaconPurpose.PermaBrig;
        var start = _maps.TileIndicesFor(gridUid, grid, xform.Coordinates);
        var old = _zones.GetValueOrDefault(ent);
        if (old != null && (old.Perma != perma || old.Grid != gridUid || old.Start != start))
            old = null;

        fault = "prison-monitor-blocked";
        if (IsTileBlocked((gridUid, grid), start, perma, out _))
            return old == null ? null : Breached(old, (gridUid, grid));

        var zone = new PrisonZone(gridUid, start, perma);
        var queue = new Queue<Vector2i>();
        zone.Tiles.Add(start);
        queue.Enqueue(start);
        var limit = perma ? PermaLimit : CellLimit;
        while (queue.TryDequeue(out var tile))
        {
            if (zone.Tiles.Count > limit)
            {
                // A known brig that has suddenly grown over the whole station has lost a wall.
                fault = "prison-monitor-too-large";
                return old == null ? null : Breached(old, (gridUid, grid));
            }

            foreach (var (offset, side, back) in Sides)
            {
                var next = tile + offset;
                if (zone.Tiles.Contains(next))
                    continue;

                if (IsSideBlocked((gridUid, grid), tile, side, perma, out var exit)
                    || IsSideBlocked((gridUid, grid), next, back, perma, out exit)
                    || IsTileBlocked((gridUid, grid), next, perma, out exit))
                {
                    if (exit is { } way)
                        zone.Exits.Add(way);
                    continue;
                }

                zone.Tiles.Add(next);
                queue.Enqueue(next);
            }
        }

        zone.Home = old?.Home ?? new HashSet<Vector2i>(zone.Tiles);
        foreach (var tile in zone.Tiles)
        {
            if (zone.Home.Contains(tile))
                continue;

            return Breached(zone, (gridUid, grid));
        }

        zone.Breach = LostFloor(zone, (gridUid, grid));
        zone.Hazard = IsDeadly(zone, (gridUid, grid));

        // Looking at every tile for furniture is not worth doing each time.
        var fresh = old != null && old.Tiles.Count == zone.Tiles.Count && _timing.CurTime < old.NextBeds;
        zone.Beds = fresh ? old!.Beds : _lodgers.CountBeds(gridUid, zone.Tiles);
        zone.NextBeds = fresh ? old!.NextBeds : _timing.CurTime + BedTime;
        if (zone.Breach && old is { Breach: false })
            NoteBreach(ent, zone);
        return zone;

        PrisonZone Breached(PrisonZone from, Entity<MapGridComponent> map)
        {
            var broken = new PrisonZone(map, start, perma) { Home = from.Home, Breach = true };
            broken.Exits.UnionWith(from.Exits);
            foreach (var tile in from.Home)
            {
                if (_maps.TryGetTileRef(map, map, tile, out var floor) && !floor.Tile.IsEmpty)
                    broken.Tiles.Add(tile);
            }

            broken.Hazard = IsDeadly(broken, map);
            broken.Beds = from.Beds;
            if (old is { Breach: false })
                NoteBreach(ent, broken);
            return broken;
        }
    }

    private void NoteBreach(EntityUid monitor, PrisonZone zone)
    {
        _debug.LogAction(monitor, "prison-breach", extra: $"perma={zone.Perma} tiles={zone.Tiles.Count}");
        Alarm(monitor, Loc.GetString(zone.Perma ? "prison-alarm-breach-perma" : "prison-alarm-breach-cell"));
    }

    private bool LostFloor(PrisonZone zone, Entity<MapGridComponent> grid)
    {
        foreach (var tile in zone.Home)
        {
            if (!_maps.TryGetTileRef(grid, grid, tile, out var floor) || floor.Tile.IsEmpty)
                return true;
        }

        return false;
    }

    private bool IsDeadly(PrisonZone zone, Entity<MapGridComponent> grid)
    {
        var map = Transform(grid).MapUid;
        foreach (var tile in zone.Tiles)
        {
            if (_atmosphere.IsHotspotActive(grid, tile))
                return true;

            // A closed inner door holds no air of its own.
            if (_atmosphere.GetTileMixture(grid.Owner, map, tile) is { } air && air.Pressure < LowPressure && !HasDoor(grid, tile))
                return true;
        }

        return false;
    }

    private bool HasDoor(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _maps.GetAnchoredEntitiesEnumerator(grid, grid, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (HasComp<DoorComponent>(uid) || HasComp<AirtightComponent>(uid))
                return true;
        }

        return false;
    }

    /// <summary>
    /// A thin window or a windoor closes one side of its tile.
    /// </summary>
    public bool IsSideBlocked(Entity<MapGridComponent> grid, Vector2i tile, AtmosDirection side, bool perma, out EntityUid? exit)
    {
        exit = null;
        var anchored = _maps.GetAnchoredEntitiesEnumerator(grid, grid, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (!TryComp<AirtightComponent>(uid, out var airtight)
                || airtight.AirBlockedDirection == AtmosDirection.All
                || (airtight.AirBlockedDirection & side) == 0x0
                || HasComp<FirelockComponent>(uid))
                continue;

            if (!HasComp<DoorComponent>(uid))
                return true;

            if (perma && !IsGuarded(uid.Value))
                continue;

            exit = uid;
            return true;
        }

        return false;
    }

    public bool IsTileBlocked(Entity<MapGridComponent> grid, Vector2i tile, bool perma, out EntityUid? exit)
    {
        exit = null;
        if (!_maps.TryGetTileRef(grid, grid, tile, out var floor) || floor.Tile.IsEmpty)
            return true;

        var anchored = _maps.GetAnchoredEntitiesEnumerator(grid, grid, tile);
        while (anchored.MoveNext(out var found))
        {
            if (found is not { } uid || HasComp<FirelockComponent>(uid))
                continue;

            if (HasComp<TurnstileComponent>(uid))
            {
                exit = uid;
                return true;
            }

            TryComp<AirtightComponent>(uid, out var airtight);
            if (airtight != null && airtight.AirBlockedDirection != AtmosDirection.All)
                continue;

            if (HasComp<DoorComponent>(uid))
            {
                if (perma && !IsGuarded(uid))
                    continue;

                exit = uid;
                return true;
            }

            if (airtight is { AirBlocked: true } || _tags.HasTag(uid, WallTag) || IsFence(uid))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Bars let the air through but nobody else.
    /// </summary>
    private bool IsFence(EntityUid uid)
    {
        return MetaData(uid).EntityPrototype?.ID is { } id
            && (id.Contains("Grille", StringComparison.Ordinal) && !id.Contains("Broken", StringComparison.Ordinal)
                || id.Contains("Fence", StringComparison.Ordinal));
    }

    private bool IsGuarded(EntityUid door)
    {
        if (!_access.GetMainAccessReader(door, out var reader))
            return false;

        foreach (var list in reader.Value.Comp.AccessLists)
        {
            if (list.Overlaps(GuardAccess))
                return true;
        }

        return false;
    }
}

/// <summary>
/// The floor of a cell or of the permanent brig as the last check found it.
/// </summary>
public sealed class PrisonZone(EntityUid grid, Vector2i start, bool perma)
{
    public readonly EntityUid Grid = grid;
    public readonly Vector2i Start = start;
    public readonly bool Perma = perma;
    public readonly HashSet<Vector2i> Tiles = new();

    /// <summary>
    /// Doors and turnstiles on the border.
    /// </summary>
    public readonly HashSet<EntityUid> Exits = new();

    /// <summary>
    /// The floor when the screen was linked. Anything beyond it has been opened by force.
    /// </summary>
    public HashSet<Vector2i> Home = new();
    public int Beds;
    public TimeSpan NextBeds;
    public bool Breach;

    /// <summary>
    /// Vacuum or fire inside.
    /// </summary>
    public bool Hazard;
}
