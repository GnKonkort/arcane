using System.Numerics;
using Content.Shared._Citadel.CCVars;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Physics;
using Content.Shared.Pinpointer;
using Content.Shared.Station;
using Content.Shared.Tag;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// One walk of a longer trip. An invalid end means the visitor itself or the place it goes to instead of a corridor beacon.
/// </summary>
public readonly record struct VisitorLeg(EntityCoordinates Place, EntityUid From = default, EntityUid To = default, bool Split = false);

/// <summary>
/// The only route planner for visitors. A far trip is cut into walks between corridor beacons, because one path request
/// gives up on a long way.
/// </summary>
public sealed class StationVisitorCorridorSystem : EntitySystem
{
    public const float DirectRange = 20f;

    // A walk that failed as a whole is tried again in pieces of this length.
    private const float PieceLength = 16f;

    // A way to or from a beacon that does not see the place is longer than the straight line.
    private const float HiddenWeight = 1.3f;
    private static readonly TimeSpan LinkMemory = TimeSpan.FromSeconds(10);
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    private readonly Dictionary<(EntityUid, EntityUid), bool> _links = new();
    private TimeSpan _linksUntil;
    private float _linkRange = 32f;

    public override void Initialize()
    {
        Subs.CVar(_cfg, CitadelCCVars.VisitorCorridorLink, value =>
        {
            _linkRange = Math.Clamp(value, 8f, 100f);
            _links.Clear();
        }, true);
    }

    public bool IsFar(EntityUid visitor, EntityCoordinates goal)
    {
        return Transform(visitor).Coordinates.TryDistance(EntityManager, goal, out var distance) && distance > DirectRange;
    }

    /// <summary>
    /// Finds the shortest chain of walks from where the visitor stands. The way to the first beacon and from the last one
    /// counts too, so a beacon behind the visitor is not picked only for being close.
    /// </summary>
    /// <param name="blocked">Walks that already failed on this trip.</param>
    public bool TryBuildPath(EntityUid visitor, EntityCoordinates goal, HashSet<(EntityUid, EntityUid)> blocked, List<VisitorLeg> legs)
    {
        legs.Clear();
        var xform = Transform(visitor);
        var here = xform.Coordinates;
        if (!blocked.Contains(default) && InLinkRange(here, goal, out _) && IsClear(here, goal))
        {
            legs.Add(new VisitorLeg(goal));
            return true;
        }

        var corridors = CollectCorridors(visitor, xform);
        var cost = new Dictionary<EntityUid, float>();
        var exits = new Dictionary<EntityUid, float>();
        var previous = new Dictionary<EntityUid, EntityUid>();
        var open = new PriorityQueue<EntityUid, float>();
        foreach (var corridor in corridors)
        {
            var place = Transform(corridor).Coordinates;
            if (!blocked.Contains((default, corridor)) && InLinkRange(here, place, out var entry))
            {
                cost[corridor] = IsClear(here, place) ? entry : entry * HiddenWeight;
                open.Enqueue(corridor, cost[corridor]);
            }

            if (!blocked.Contains((corridor, default)) && InLinkRange(place, goal, out var exit))
                exits[corridor] = IsClear(place, goal) ? exit : exit * HiddenWeight;
        }

        if (exits.Count == 0)
            return false;

        var best = float.MaxValue;
        var last = EntityUid.Invalid;
        while (open.TryDequeue(out var current, out var reached) && reached < best)
        {
            if (reached > cost[current])
                continue;

            if (exits.TryGetValue(current, out var exit) && reached + exit < best)
            {
                best = reached + exit;
                last = current;
            }

            var from = Transform(current).Coordinates;
            foreach (var next in corridors)
            {
                if (next == current || blocked.Contains((current, next)))
                    continue;

                if (!InLinkRange(from, Transform(next).Coordinates, out var step) || !IsLinked(current, next))
                    continue;

                var total = reached + step;
                if (cost.TryGetValue(next, out var known) && known <= total)
                    continue;

                cost[next] = total;
                previous[next] = current;
                open.Enqueue(next, total);
            }
        }

        if (!last.IsValid())
            return false;

        if (!SamePlace(Transform(last).Coordinates, goal))
            legs.Add(new VisitorLeg(goal, last));

        for (var beacon = last; beacon.IsValid(); beacon = previous.GetValueOrDefault(beacon))
            legs.Add(new VisitorLeg(Transform(beacon).Coordinates, previous.GetValueOrDefault(beacon), beacon));

        legs.Reverse();
        return true;
    }

    /// <summary>
    /// Cuts the first walk into shorter ones when only its length can be the problem: nothing but wall-free floor lies between.
    /// </summary>
    public bool TrySplit(EntityUid visitor, List<VisitorLeg> legs)
    {
        if (legs.Count == 0 || legs[0].Split)
            return false;

        var leg = legs[0];
        var xform = Transform(visitor);
        if (xform.GridUid is not { } grid || _transform.GetGrid(leg.Place) != grid)
            return false;

        if (!xform.Coordinates.TryDistance(EntityManager, leg.Place, out var distance) || distance <= PieceLength || !IsClear(xform.Coordinates, leg.Place))
            return false;

        var start = _transform.WithEntityId(xform.Coordinates, grid).Position;
        var end = _transform.WithEntityId(leg.Place, grid).Position;
        var count = (int) MathF.Ceiling(distance / PieceLength);
        legs[0] = leg with { Split = true };
        for (var i = count - 1; i > 0; i--)
            legs.Insert(0, leg with { Place = new EntityCoordinates(grid, Vector2.Lerp(start, end, (float) i / count)), Split = true });

        return true;
    }

    public bool TryPickCorridor(EntityUid visitor, TransformComponent xform, Predicate<EntityUid> suits, out EntityUid goal)
    {
        goal = default;
        var options = CollectCorridors(visitor, xform).FindAll(suits);
        if (options.Count == 0)
            return false;

        goal = _random.Pick(options);
        return true;
    }

    private List<EntityUid> CollectCorridors(EntityUid visitor, TransformComponent xform)
    {
        var list = new List<EntityUid>();
        var station = _stations.GetOwningStation(visitor, xform);
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var beacon, out var purpose, out var nav, out var beaconXform))
        {
            if (purpose.Purpose != StationVisitorBeaconPurpose.Corridor || !nav.Enabled || beaconXform.MapID != xform.MapID)
                continue;
            if (station != null && _stations.GetOwningStation(beacon, beaconXform) != station)
                continue;
            list.Add(beacon);
        }

        return list;
    }

    private bool InLinkRange(EntityCoordinates from, EntityCoordinates to, out float distance)
    {
        return from.TryDistance(EntityManager, to, out distance) && distance <= _linkRange;
    }

    private bool IsLinked(EntityUid from, EntityUid to)
    {
        if (_timing.CurTime >= _linksUntil)
        {
            _links.Clear();
            _linksUntil = _timing.CurTime + LinkMemory;
        }

        var pair = from.Id < to.Id ? (from, to) : (to, from);
        if (!_links.TryGetValue(pair, out var linked))
            _links[pair] = linked = IsClear(Transform(from).Coordinates, Transform(to).Coordinates);

        return linked;
    }

    /// <summary>
    /// Only walls break a straight line. Doors, windows, and furniture do not.
    /// </summary>
    private bool IsClear(EntityCoordinates from, EntityCoordinates to)
    {
        var origin = _transform.ToMapCoordinates(from);
        var target = _transform.ToMapCoordinates(to);
        if (origin.MapId != target.MapId)
            return false;

        var delta = target.Position - origin.Position;
        var length = delta.Length();
        if (length <= 0.01f)
            return true;

        var ray = new CollisionRay(origin.Position, delta / length, (int) (CollisionGroup.Impassable | CollisionGroup.InteractImpassable));
        foreach (var hit in _physics.IntersectRay(origin.MapId, ray, length, returnOnFirstHit: false))
        {
            if (_tags.HasTag(hit.HitEntity, WallTag))
                return false;
        }

        return true;
    }

    private bool SamePlace(EntityCoordinates left, EntityCoordinates right)
    {
        return left.TryDistance(EntityManager, right, out var distance) && distance <= 0.4f;
    }
}
