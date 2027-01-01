using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle.Components;
using Content.Shared.Light.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// How pleasant a room is to live in, and what it lacks. The sum of the parts is 100.
/// </summary>
public sealed partial class LodgerMonitorSystem
{
    private const int CosyRoom = 70;
    private const int PoorRoom = 40;
    private const int BedComfort = 20;
    private const int LightComfort = 15;
    private const int CleanComfort = 15;
    private const int DirtPenalty = 4;
    private const int SeatComfort = 10;
    private const int TableComfort = 10;
    private const int StorageComfort = 10;
    private const int DecorComfort = 5;
    private const int DecorKinds = 3;
    private const int SpaceComfort = 5;
    private const int RoomyBed = 6;
    private const int DirtLimit = 2;
    private const float LightRange = 7f;
    private static readonly TimeSpan ComfortInterval = TimeSpan.FromSeconds(6);

    // Families of prototypes that count as decoration. Different families count, many posters are still one.
    private static readonly string[] DecorNames = ["Painting", "Poster", "PottedPlant", "Carpet", "Curtain", "Aquarium", "Plushie", "Figurine", "Lamp", "Flower", "Banner", "Statue"];

    private readonly Dictionary<EntityUid, (int Score, HashSet<string> Lacks, TimeSpan At)> _comfort = new();
    private readonly Dictionary<EntityUid, int> _rent = new();

    public int Comfort(EntityUid monitor)
    {
        return Inspect(monitor).Score;
    }

    private bool Lacks(EntityUid monitor, string what)
    {
        return Inspect(monitor).Lacks.Contains(what);
    }

    private (int Score, HashSet<string> Lacks, TimeSpan At) Inspect(EntityUid monitor)
    {
        if (!_rooms.TryGetValue(monitor, out var room))
            return (0, [], TimeSpan.Zero);

        if (_comfort.TryGetValue(monitor, out var known) && _timing.CurTime - known.At < ComfortInterval)
            return known;

        var seats = 0;
        var tables = 0;
        var storages = 0;
        var beds = 0;
        var dirt = 0;
        var decor = new HashSet<string>();
        var seen = new HashSet<EntityUid>();
        foreach (var tile in room.Tiles)
        {
            foreach (var uid in _lookup.GetLocalEntitiesIntersecting(room.Grid, tile, -0.1f, LookupFlags.Uncontained))
            {
                if (!seen.Add(uid))
                    continue;

                var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
                if (IsDirt(uid))
                    dirt++;
                else if (IsBed(uid))
                    beds++;
                else if (HasComp<StrapComponent>(uid))
                    seats++;
                else if (HasComp<EntityStorageComponent>(uid) || HasComp<StorageComponent>(uid) && Transform(uid).Anchored)
                    storages++;
                else if (id.StartsWith("Table", StringComparison.Ordinal))
                    tables++;

                foreach (var name in DecorNames)
                {
                    if (id.Contains(name, StringComparison.Ordinal))
                        decor.Add(name);
                }
            }
        }

        // Pictures hang on the walls around the room.
        var lacks = new HashSet<string>();
        var score = BedComfort;
        foreach (var wall in WallDecor(room))
        {
            decor.Add(wall);
        }

        Count(LightComfort, IsLit(monitor), "light");
        Count(SeatComfort, seats > 0, "seat");
        Count(TableComfort, tables > 0, "table");
        Count(StorageComfort, storages > 0, "storage");
        Count(SpaceComfort, room.Tiles.Count >= RoomyBed * Math.Max(beds, 1), "space");
        score += Math.Max(0, CleanComfort - dirt * DirtPenalty);
        if (dirt >= DirtLimit)
            lacks.Add("clean");
        score += Math.Min(decor.Count, DecorKinds) * DecorComfort;
        if (decor.Count == 0)
            lacks.Add("decor");

        var result = (score, lacks, _timing.CurTime);
        _comfort[monitor] = result;
        return result;

        void Count(int value, bool good, string name)
        {
            if (good)
                score += value;
            else
                lacks.Add(name);
        }
    }

    private HashSet<string> WallDecor(Room room)
    {
        var found = new HashSet<string>();
        foreach (var tile in room.Tiles)
        {
            foreach (var offset in Offsets)
            {
                if (room.Tiles.Contains(tile + offset))
                    continue;

                foreach (var uid in _lookup.GetLocalEntitiesIntersecting(room.Grid, tile + offset, -0.1f, LookupFlags.Uncontained))
                {
                    var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
                    foreach (var name in DecorNames)
                    {
                        if (id.Contains(name, StringComparison.Ordinal))
                            found.Add(name);
                    }
                }
            }
        }

        return found;
    }

    private bool IsLit(EntityUid monitor)
    {
        if (!TryRoomPlace(monitor, out var place))
            return false;

        foreach (var light in _lookup.GetEntitiesInRange<PointLightComponent>(place.Coordinates, LightRange))
        {
            if (light.Comp.Enabled && light.Comp.Energy > 0.3f && light.Comp.Radius > 2f && _examine.InRangeUnOccluded(light.Owner, place.Coordinates, LightRange))
                return true;
        }

        return false;
    }

    private string LacksText(EntityUid monitor)
    {
        var lacks = Inspect(monitor).Lacks;
        if (!_rooms.ContainsKey(monitor))
            return string.Empty;

        if (lacks.Count == 0)
            return Loc.GetString("lodger-monitor-lacks-nothing");

        var names = new List<string>();
        foreach (var what in lacks)
        {
            names.Add(Loc.GetString($"lodger-monitor-lacks-{what}"));
        }

        return Loc.GetString("lodger-monitor-lacks", ("list", string.Join(", ", names)));
    }

    /// <summary>
    /// A place in the lodger's own room, for hiding or for a quiet evening.
    /// </summary>
    public EntityCoordinates? HomeSpot(EntityUid uid)
    {
        return TryComp<LodgerComponent>(uid, out var lodger) && TryStandingSpot(lodger.Monitor, out var spot) ? spot : null;
    }
}
