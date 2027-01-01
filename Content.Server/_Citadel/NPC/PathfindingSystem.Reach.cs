using System.Numerics;
using System.Threading;
using Robust.Shared.Map;

namespace Content.Server.NPC.Pathfinding;

/// <summary>
/// Searches for a whole station. An ordinary request gives up after a few hundred nodes, so it cannot tell whether a far
/// place is reachable. This one visits every node once, so it is meant for rare decisions and not for walking.
/// </summary>
public sealed partial class PathfindingSystem
{
    private const int ReachNodeLimit = 60000;

    /// <summary>
    /// Everything the NPC can walk to on its grid, under the same rules as its ordinary paths.
    /// </summary>
    /// <param name="npc">Who walks.</param>
    /// <param name="limit">The longest way worth looking at. It keeps a search for something near cheap.</param>
    public PathReach? GetReach(EntityUid npc, float limit = float.MaxValue)
    {
        var start = Transform(npc).Coordinates;
        if (GetPoly(start) is not { } first)
            return null;

        var request = GetRequest(npc, start, start, 0f, CancellationToken.None, GetFlags(npc));
        var frontier = new System.Collections.Generic.PriorityQueue<PathPoly, float>();
        frontier.Enqueue(first, 0f);
        request.CostSoFar[first] = 0f;
        var count = 0;
        while (count < ReachNodeLimit && frontier.TryDequeue(out var current, out var cost))
        {
            if (cost > request.CostSoFar[current])
                continue;

            if (cost > limit)
                break;

            count++;
            foreach (var neighbor in current.Neighbors)
            {
                if (neighbor.GraphUid != first.GraphUid || !neighbor.IsValid())
                    continue;

                var step = GetTileCost(request, current, neighbor);
                if (step <= 0f)
                    continue;

                var total = cost + step;
                if (request.CostSoFar.TryGetValue(neighbor, out var known) && known <= total)
                    continue;

                request.CostSoFar[neighbor] = total;
                request.CameFrom[neighbor] = current;
                frontier.Enqueue(neighbor, total);
            }
        }

        return new PathReach(request.CostSoFar, request.CameFrom);
    }

    public bool CanReach(PathReach reach, EntityCoordinates place)
    {
        return GetPoly(place) is { } poly && reach.Cost.ContainsKey(poly);
    }

    /// <summary>
    /// The reachable tile nearest to a place that is itself taken, such as a machine.
    /// </summary>
    public bool TryFindNear(PathReach reach, EntityCoordinates place, int radius, out EntityCoordinates spot, out float cost)
    {
        spot = default;
        cost = 0f;
        var best = float.MaxValue;
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                var offset = new Vector2(x, y);
                var option = place.Offset(offset);
                if (offset.Length() >= best || GetPoly(option) is not { } poly || !reach.Cost.TryGetValue(poly, out var total))
                    continue;

                best = offset.Length();
                spot = option;
                cost = total;
            }
        }

        return best < float.MaxValue;
    }

    /// <summary>
    /// The way to a reachable place as a chain of short walks. The last one ends at the place itself.
    /// </summary>
    public List<EntityCoordinates> GetStops(PathReach reach, EntityCoordinates place, float length)
    {
        var stops = new List<EntityCoordinates> { place };
        if (GetPoly(place) is not { } poly || !reach.Cost.ContainsKey(poly))
            return stops;

        var walked = 0f;
        while (reach.Previous.TryGetValue(poly, out var previous))
        {
            walked += Vector2.Distance(poly.Box.Center, previous.Box.Center);
            poly = previous;

            // Nobody should stop in a doorway.
            if (walked < length || (poly.Data.Flags & Content.Shared.NPC.PathfindingBreadcrumbFlag.Door) != 0x0 || !reach.Previous.ContainsKey(poly))
                continue;

            walked = 0f;
            stops.Add(poly.Coordinates);
        }

        stops.Reverse();
        return stops;
    }
}

/// <summary>
/// Nodes an NPC can walk to, with the cost of the way and the node before each of them.
/// </summary>
public sealed record PathReach(Dictionary<PathPoly, float> Cost, Dictionary<PathPoly, PathPoly> Previous);
