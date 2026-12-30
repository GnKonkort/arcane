using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.Visitors;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Confirms a visitor can reach the chosen tile. Unreachable beacons fall back to a nearby open tile.
/// </summary>
public sealed class StationVisitorRouteSystem : EntitySystem
{
    private const int SampleLimit = 24;
    private const int SampleRadius = 5;

    // A point on the way only has to be passed, so it is not worth a long search.
    private const int TransitSampleLimit = 8;
    private const int TransitSampleRadius = 2;

    [Dependency] private readonly PathfindingSystem _pathfinding = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly StationVisitorHygieneSystem _hygiene = default!;

    private readonly Dictionary<EntityUid, RouteJob> _jobs = new();

    public override void Update(float frameTime)
    {
        var finished = new List<EntityUid>();
        foreach (var (uid, job) in _jobs)
        {
            if (!Exists(uid) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            {
                finished.Add(uid);
                continue;
            }

            if (!Nullable.Equals(visitor.TravelTarget, job.Target))
            {
                finished.Add(uid);
                continue;
            }

            if (!job.Task.IsCompleted)
                continue;

            // Same completed-task read the pathfinder already uses on the main thread.
#pragma warning disable RA0004
            var path = job.Task.IsFaulted ? null : job.Task.Result;
#pragma warning restore RA0004
            if (path == null || path.Result != PathResult.Path)
            {
                if (job.Direct)
                {
                    visitor.RouteDirect = true;
                    Accept(visitor, job.Target);
                    finished.Add(uid);
                    continue;
                }

                if (TryStartSample(uid, visitor, job))
                    continue;

                if (TryComp<StationVisitorDriveComponent>(uid, out var failedDrive) && failedDrive.Current == VisitorDrive.Hygiene)
                    _hygiene.ShowerDebug($"route failed {ToPrettyString(uid)} path={path?.Result.ToString() ?? "null"} target={job.Target}");

                FailRoute(visitor);
                finished.Add(uid);
                continue;
            }

            if (TryComp<StationVisitorDriveComponent>(uid, out var okDrive) && okDrive.Current == VisitorDrive.Hygiene)
                _hygiene.ShowerDebug($"route ok {ToPrettyString(uid)} target={job.Current}");
            Accept(visitor, job.Current);
            finished.Add(uid);
        }

        foreach (var uid in finished)
            _jobs.Remove(uid);

        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if (visitor.TravelTarget is not { } target)
            {
                visitor.RouteReady = true;
                visitor.RouteChecked = null;
                continue;
            }

            if (visitor.RouteReady && Nullable.Equals(visitor.RouteChecked, target))
                continue;

            if (visitor.RouteFailed || _jobs.ContainsKey(uid))
                continue;

            StartRoute(uid, visitor, xform, target);
        }
    }

    private void StartRoute(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, EntityCoordinates target)
    {
        visitor.RouteReady = false;
        if (TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.SexPhase == StationVisitorSexPhase.Walking
            && Nullable.Equals(social.SexSpot, target))
        {
            Accept(visitor, target);
            return;
        }

        _jobs[uid] = new RouteJob
        {
            Target = target,
            Current = target,
            // Docked grids share paths. Without one the visitor still tries to walk straight across.
            Direct = xform.GridUid != _transform.GetGrid(target),
            Transit = visitor.RouteTransit,
            Task = RequestPath(uid, xform.Coordinates, target, visitor.RouteTransit),
        };
    }

    private bool TryStartSample(EntityUid uid, StationVisitorComponent visitor, RouteJob job)
    {
        if (job.Samples == null)
            job.Samples = CollectSamples(job.Target, job.Transit);

        while (job.SampleIndex < job.Samples.Count)
        {
            var sample = job.Samples[job.SampleIndex++];
            if (!TryComp(uid, out TransformComponent? xform))
                return false;

            job.Current = sample;
            job.Task = RequestPath(uid, xform.Coordinates, sample, job.Transit);
            return true;
        }

        return false;
    }

    private List<EntityCoordinates> CollectSamples(EntityCoordinates target, bool transit)
    {
        var samples = new List<EntityCoordinates>();
        var gridUid = _transform.GetGrid(target);
        if (gridUid == null || !TryComp<MapGridComponent>(gridUid.Value, out var grid))
            return samples;

        var origin = _maps.LocalToTile(gridUid.Value, grid, target);
        var offsets = new List<Vector2i>();

        // Nearest rings first, so the visitor ends up beside the place whenever it can.
        for (var radius = 1; radius <= (transit ? TransitSampleRadius : SampleRadius); radius++)
        {
            var ring = new List<Vector2i>();
            for (var x = -radius; x <= radius; x++)
            {
                for (var y = -radius; y <= radius; y++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) != radius)
                        continue;
                    ring.Add(new Vector2i(x, y));
                }
            }

            _random.Shuffle(ring);
            offsets.AddRange(ring);
        }

        foreach (var offset in offsets)
        {
            if (samples.Count >= (transit ? TransitSampleLimit : SampleLimit))
                break;

            var tile = origin + offset;
            if (!_maps.TryGetTileRef(gridUid.Value, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                continue;

            samples.Add(_maps.GridTileToLocal(gridUid.Value, grid, tile));
        }

        return samples;
    }

    private Task<PathResultEvent> RequestPath(EntityUid uid, EntityCoordinates start, EntityCoordinates end, bool transit)
    {
        var flags = _pathfinding.GetFlags(uid);
        if (flags == PathFlags.None)
            flags = PathFlags.Interact | PathFlags.PreferPublic;

        return _pathfinding.GetPath(uid, start, end, transit ? StationVisitorDriveSystem.TransitRange : StationVisitorDriveSystem.ArriveRange, CancellationToken.None, flags);
    }

    private static void Accept(StationVisitorComponent visitor, EntityCoordinates coords)
    {
        visitor.TravelTarget = coords;
        visitor.RouteChecked = coords;
        visitor.RouteReady = true;
    }

    private static void FailRoute(StationVisitorComponent visitor)
    {
        visitor.RouteFailed = true;
        visitor.TravelTarget = null;
        visitor.RouteChecked = null;
        visitor.RouteReady = true;
    }

    private sealed class RouteJob
    {
        public EntityCoordinates Target;
        public EntityCoordinates Current;
        public Task<PathResultEvent> Task = null!;
        public List<EntityCoordinates>? Samples;
        public int SampleIndex;
        public bool Direct;
        public bool Transit;
    }
}
