using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle.Components;
using Content.Shared.Fluids.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Life in the lodger's own room: a nap on the bed and throwing out rubbish. Each lodger also values one thing in a room above others.
/// </summary>
public sealed partial class LodgerMonitorSystem
{
    private const float ChoreReach = 1.3f;
    private const int TasteComfort = 15;
    private static readonly string[] Tastes = ["light", "clean", "decor", "space", "storage"];

    private void SettleIn(LodgerComponent lodger)
    {
        lodger.Taste = _random.Pick(Tastes);
        lodger.NextNap = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(5f, 12f));
        lodger.NextTidy = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(2f, 4f));
        lodger.NapUntil = null;
        lodger.Chore = null;
    }

    /// <summary>
    /// Comfort of the room as this lodger sees it.
    /// </summary>
    private int ComfortFor(LodgerComponent lodger)
    {
        var comfort = Comfort(lodger.Monitor);
        if (!_rooms.ContainsKey(lodger.Monitor) || lodger.Taste.Length == 0)
            return comfort;

        return Math.Clamp(comfort + (Lacks(lodger.Monitor, lodger.Taste) ? -TasteComfort : TasteComfort), 0, 100);
    }

    public bool IsNapping(EntityUid uid)
    {
        return CompOrNull<LodgerComponent>(uid)?.NapUntil != null;
    }

    public bool WantsHomeLife(EntityUid uid)
    {
        return TryComp<LodgerComponent>(uid, out var lodger)
            && (lodger.NapUntil != null || lodger.Chore != null || _timing.CurTime >= lodger.NextNap || _timing.CurTime >= lodger.NextTidy)
            && IsInRoom(uid, lodger.Monitor)
            && !HostingGuest(uid)
            && !_visitors.IsStationInDanger(uid);
    }

    public bool FindHomeLife(EntityUid uid)
    {
        if (!TryComp<LodgerComponent>(uid, out var lodger))
            return false;

        lodger.Chore = null;
        lodger.NapUntil = null;
        if (_timing.CurTime >= lodger.NextTidy)
        {
            lodger.NextTidy = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(3f, 6f));

            // Someone in a bad mood leaves the mess to others.
            if (_persona.Level(uid) != VisitorMood.Bad)
                lodger.Chore = FindDirt(lodger.Monitor);
        }

        if (lodger.Chore == null && _timing.CurTime >= lodger.NextNap)
        {
            lodger.NextNap = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(12f, 20f));
            lodger.Chore = FindFreeBed(lodger.Monitor);
        }

        if (lodger.Chore is not { } goal)
            return false;

        if (!_transform.InRange(uid, goal, ChoreReach))
            _visitors.SetMoveTarget(uid, goal);
        return true;
    }

    public VisitorStep HomeLifeStep(EntityUid uid)
    {
        if (!TryComp<LodgerComponent>(uid, out var lodger)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || lodger.Chore is not { } goal
            || TerminatingOrDeleted(goal))
            return VisitorStep.Failed;

        if (!IsBed(goal))
            return Tidy(uid, lodger, goal) ? VisitorStep.Done : VisitorStep.Failed;

        if (lodger.NapUntil is not { } until)
        {
            if (!_visitors.TryTakeSeat(uid, goal))
                return VisitorStep.Failed;

            lodger.NapUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(70f, 130f));
            visitor.SitUntil = lodger.NapUntil.Value;
            _persona.Gesture(uid, "lie-down");
            return VisitorStep.Running;
        }

        // Somebody pulled the sleeper off the bed.
        if (!_buckle.IsBuckled(uid))
            return VisitorStep.Failed;

        if (_timing.CurTime < until)
            return VisitorStep.Running;

        _persona.Feel(uid, "slept", 10, 12f);
        _persona.Gesture(uid, "wake");
        return VisitorStep.Done;
    }

    public void StopHomeLife(EntityUid uid, bool failed)
    {
        if (!TryComp<LodgerComponent>(uid, out var lodger))
            return;

        if (lodger.NapUntil != null && TryComp<StationVisitorComponent>(uid, out var visitor))
            _visitors.StandUp((uid, visitor));
        lodger.NapUntil = null;
        lodger.Chore = null;
    }

    private bool Tidy(EntityUid uid, LodgerComponent lodger, EntityUid dirt)
    {
        // It may have been picked up or carried away on the way here.
        if (!IsDirt(dirt) || _containers.IsEntityInContainer(dirt) || !_transform.InRange(uid, dirt, ChoreReach + 0.3f))
            return false;

        _persona.Gesture(uid, HasComp<PuddleComponent>(dirt) ? "wipe" : "tidy");
        Del(dirt);
        _comfort.Remove(lodger.Monitor);

        // The crew is not paid for what the lodger has done itself.
        if (!Lacks(lodger.Monitor, "clean"))
        {
            var query = EntityQueryEnumerator<LodgerComponent>();
            while (query.MoveNext(out _, out var other))
            {
                if (other.Monitor == lodger.Monitor && other.Tasks.RemoveAll(task => task.Key == "clean") > 0)
                    Wait(other, "clean", 5f);
            }
        }

        return true;
    }

    private bool IsDirt(EntityUid uid)
    {
        return HasComp<PuddleComponent>(uid) || _tags.HasTag(uid, "Trash");
    }

    private EntityUid? FindDirt(EntityUid monitor)
    {
        if (!_rooms.TryGetValue(monitor, out var room))
            return null;

        foreach (var tile in room.Tiles)
        {
            foreach (var uid in _lookup.GetLocalEntitiesIntersecting(room.Grid, tile, -0.1f, LookupFlags.Uncontained))
            {
                if (IsDirt(uid))
                    return uid;
            }
        }

        return null;
    }

    private EntityUid? FindFreeBed(EntityUid monitor)
    {
        return _rooms.TryGetValue(monitor, out var room) ? FindFreeBed(room.Grid, room.Tiles) : null;
    }

    public EntityUid? FindFreeBed(EntityUid grid, HashSet<Vector2i> tiles)
    {
        foreach (var bed in BedsOnTiles(grid, tiles))
        {
            if (TryComp<StrapComponent>(bed, out var strap) && strap.BuckledEntities.Count < PlacesIn(bed))
                return bed;
        }

        return null;
    }
}
