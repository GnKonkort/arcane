using Content.Shared._Citadel.Visitors;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Passing the time behind bars: a walk from wall to wall and a nap on a free bed.
/// </summary>
public sealed partial class StationVisitorPrisonSystem
{
    private const int WalkTries = 15;

    public bool WantsPrisonLife(EntityUid uid)
    {
        return TryComp<PrisonerComponent>(uid, out var prisoner)
            && !prisoner.Fugitive
            && (prisoner.NapUntil != null || _timing.CurTime >= prisoner.NextLife)
            && _monitors.TryGetZone(prisoner.Monitor, out var zone)
            && IsInside(zone, Transform(uid).Coordinates, false);
    }

    public bool FindPrisonLife(EntityUid uid)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner)
            || !_monitors.TryGetZone(prisoner.Monitor, out var zone)
            || !TryComp<MapGridComponent>(zone.Grid, out var grid))
            return false;

        prisoner.NapUntil = null;
        prisoner.Bed = null;
        prisoner.NextLife = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(20f, 50f));
        if (_paths.GetReach(uid, EscapeReach) is not { } reach)
            return false;

        // After the term nobody feels like sleeping.
        if (prisoner.ServedAt == null
            && _random.Prob(0.35f)
            && _lodgers.FindFreeBed(zone.Grid, zone.Tiles) is { } bed
            && _paths.TryFindNear(reach, Transform(bed).Coordinates, 1, out _, out _))
        {
            prisoner.Bed = bed;
            _visitors.SetMoveTarget(uid, bed);
            return true;
        }

        var tiles = new List<Vector2i>(zone.Tiles);
        for (var i = 0; i < WalkTries; i++)
        {
            var tile = _random.Pick(tiles);
            var place = _maps.GridTileToLocal(zone.Grid, grid, tile);
            if (_lodgers.HasFurniture(zone.Grid, grid, tile) || !_paths.CanReach(reach, place))
                continue;

            _visitors.SetMoveTarget(uid, place);
            return true;
        }

        return false;
    }

    public VisitorStep PrisonLifeStep(EntityUid uid)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return VisitorStep.Failed;

        if (prisoner.Bed is not { } bed)
        {
            if (_random.Prob(0.3f))
                _persona.Gesture(uid, "jail-idle");
            return VisitorStep.Done;
        }

        if (prisoner.NapUntil is not { } until)
        {
            if (TerminatingOrDeleted(bed) || !_visitors.TryTakeSeat(uid, bed))
                return VisitorStep.Failed;

            prisoner.NapUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(40f, 100f));
            visitor.SitUntil = prisoner.NapUntil.Value;
            return VisitorStep.Running;
        }

        if (!_buckle.IsBuckled(uid))
            return VisitorStep.Failed;

        if (_timing.CurTime < until)
            return VisitorStep.Running;

        prisoner.NapUntil = null;
        _persona.Feel(uid, "slept", 8, 8f);
        return VisitorStep.Done;
    }

    public void StopPrisonLife(EntityUid uid, bool failed)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner))
            return;

        if (prisoner.Bed != null && TryComp<StationVisitorComponent>(uid, out var visitor))
            _visitors.StandUp((uid, visitor));
        prisoner.Bed = null;
        prisoner.NapUntil = null;
    }
}
