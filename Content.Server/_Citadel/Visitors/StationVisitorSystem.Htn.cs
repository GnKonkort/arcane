using Content.Goobstation.Shared.Vehicles;
using Content.Server.Shuttles.Components;
using Content.Shared._Citadel.Visitors;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Bed.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Pinpointer;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorSystem
{
    private static readonly TimeSpan SitPause = TimeSpan.FromSeconds(4);
    private const float WheelchairReach = 1.4f;
    private const float LeaveRange = 1.8f;
    private const float SamePlaceRange = 6f;
    private const int FavoriteWeight = 4;
    private static readonly TimeSpan WanderCooldown = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan WanderRetry = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StrapPatience = TimeSpan.FromMinutes(5);
    private const float SeatRange = 5f;
    private const float TableRange = 2.2f;

    public void SetMoveTarget(EntityUid uid, EntityCoordinates target)
    {
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            visitor.TravelTarget = target;
    }

    /// <summary>
    /// Walks to a thing and keeps an eye on it: the trip follows it when it moves and ends when it is taken.
    /// </summary>
    public void SetMoveTarget(EntityUid uid, EntityUid target)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return;

        visitor.TravelTarget = Transform(target).Coordinates;
        visitor.TravelEntity = target;
    }

    public bool WantsLeave(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.Leaving
            && visitor.LeaveGoal != null
            && !_social.IsHeld(uid);
    }

    public bool FindLeave(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.LeaveGoal is not { } goal)
            return false;

        SetMoveTarget(uid, goal);
        return true;
    }

    /// <summary>
    /// The visitor is removed as soon as it is close enough, so standing here means the spot itself is closed off.
    /// </summary>
    public VisitorStep LeaveStep(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.LeaveGoal is { } goal
            && Transform(uid).Coordinates.TryDistance(EntityManager, goal, out var distance)
            && distance <= LeaveRange
                ? VisitorStep.Running
                : VisitorStep.Failed;
    }

    public void StopLeave(EntityUid uid, bool failed)
    {
        if (failed && TryComp<StationVisitorComponent>(uid, out var visitor))
            visitor.LeaveGoal = null;
    }

    /// <summary>
    /// Sits down. A seat can throw the visitor off at once, and then it waits a little instead of trying again every tick.
    /// </summary>
    public bool TryTakeSeat(EntityUid uid, EntityUid seat)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || _timing.CurTime < visitor.NextSit)
            return false;

        if (!_buckle.TryBuckle(uid, uid, seat, popup: false))
            return false;

        visitor.NextSit = _timing.CurTime + SitPause;
        return _buckle.IsBuckled(uid);
    }

    public void StandUp(Entity<StationVisitorComponent> ent)
    {
        if (_buckle.IsBuckled(ent) && !IsInWheelchair(ent))
        {
            _buckle.TryUnbuckle(ent, ent, popup: false);

            // Whatever it sat for, its legs are rested now.
            ent.Comp.NextLeisure = _timing.CurTime + SeatPause(ent);
        }

        ent.Comp.SitUntil = TimeSpan.Zero;
    }

    /// <summary>
    /// How long a visitor stays on its feet before it looks for a seat without a reason.
    /// </summary>
    private TimeSpan SeatPause(EntityUid uid)
    {
        var patience = CompOrNull<StationVisitorSocialComponent>(uid)?.Character switch
        {
            StationVisitorCharacter.Calm => 0.75f,
            StationVisitorCharacter.Lively or StationVisitorCharacter.Curious => 1.5f,
            _ => 1f,
        };
        return TimeSpan.FromMinutes(_random.NextFloat(4f, 8f) * patience);
    }

    public bool WantsDisembark(EntityUid uid)
    {
        return Transform(uid).GridUid is { } grid
            && HasComp<ArrivalsShuttleComponent>(grid)
            && !HasComp<FTLComponent>(grid);
    }

    public bool FindDisembark(EntityUid uid)
    {
        var xform = Transform(uid);
        if (!TryComp<ArrivalsShuttleComponent>(xform.GridUid, out var shuttle))
            return false;

        if (!TryPickSpawn(xform.MapID, shuttle.Station, out var coords))
        {
            if (!TryPickBeacon(uid, xform, out var beacon))
                return false;

            coords = Transform(beacon).Coordinates;
        }

        SetMoveTarget(uid, coords);
        return true;
    }

    public bool WantsSexWalk(EntityUid uid)
    {
        return _social.TryGetSexWalk(uid, out _);
    }

    public bool FindSexWalk(EntityUid uid)
    {
        if (!_social.TryGetSexWalk(uid, out var spot) || spot is not { } target)
            return false;

        SetMoveTarget(uid, target);
        return true;
    }

    /// <summary>
    /// Someone else is busy with the visitor: a talk window, an intimate act, or a strap the visitor did not take itself.
    /// </summary>
    public bool WantsHold(EntityUid uid)
    {
        return _social.IsHeld(uid) || IsStrappedByOther(uid);
    }

    public VisitorStep HoldStep(EntityUid uid)
    {
        return WantsHold(uid) ? VisitorStep.Running : VisitorStep.Done;
    }

    private bool IsStrappedByOther(EntityUid uid)
    {
        if (!TryComp<BuckleComponent>(uid, out var buckle)
            || buckle.BuckledTo is not { } strap
            || HasComp<VehicleComponent>(strap)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || visitor.SitUntil != TimeSpan.Zero)
            return false;

        if (TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.Chair == strap)
            return false;

        if ((HasComp<OperatingTableComponent>(strap) || HasComp<HealOnBuckleComponent>(strap)) && _beacons.WantsTreatment(uid))
            return true;

        return buckle.BuckleTime is { } since && _timing.CurTime - since < StrapPatience;
    }

    public bool WantsWheelchair(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.NeedsWheelchair
            && !IsInWheelchair(uid);
    }

    public bool FindWheelchair(EntityUid uid)
    {
        if (!TryFindWheelchair(Transform(uid), out var chair, out _))
            return false;

        SetMoveTarget(uid, chair);
        return true;
    }

    public VisitorStep WheelchairStep(EntityUid uid)
    {
        return TryTakeWheelchair(uid) ? VisitorStep.Done : VisitorStep.Failed;
    }

    private bool TryTakeWheelchair(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryFindWheelchair(Transform(uid), out var chair, out var distance)
            || distance > WheelchairReach)
            return false;

        StandUp((uid, visitor));
        return _buckle.TryBuckle(uid, uid, chair, popup: false);
    }

    private bool TryFindWheelchair(TransformComponent xform, out EntityUid closest, out float closestDist)
    {
        closest = default;
        closestDist = float.MaxValue;
        var chairs = EntityQueryEnumerator<VehicleComponent, TransformComponent>();
        while (chairs.MoveNext(out var chair, out var vehicle, out var chairXform))
        {
            if (vehicle.Driver != null || chairXform.MapID != xform.MapID)
                continue;

            if (MetaData(chair).EntityPrototype?.ID is not ("VehicleWheelchair" or "VehicleHoverchair"))
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, chairXform.Coordinates, out var dist) || dist >= closestDist)
                continue;

            closest = chair;
            closestDist = dist;
        }

        return closest.IsValid();
    }

    /// <summary>
    /// A short rest on a free seat nearby. A visitor left on a seat by another drive is stood up here too.
    /// </summary>
    public bool WantsSeat(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        if (_buckle.IsBuckled(uid))
            return !IsInWheelchair(uid);

        return !visitor.NeedsWheelchair && _timing.CurTime >= visitor.NextLeisure;
    }

    public bool FindSeat(EntityUid uid)
    {
        if (_buckle.IsBuckled(uid))
            return true;

        // A seat next to somebody is better than an empty corner, except for the shy.
        EntityUid? best = null;
        var bestScore = float.MinValue;
        var shy = CompOrNull<StationVisitorSocialComponent>(uid)?.Character == StationVisitorCharacter.Shy;
        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(Transform(uid).Coordinates, SeatRange))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<VehicleComponent>(strap) || !_prison.Allows(uid, strap))
                continue;

            var score = CountSeated(uid, Transform(strap).Coordinates) * (shy ? -1f : 1f) + _random.NextFloat(0.8f);
            if (score <= bestScore)
                continue;

            best = strap;
            bestScore = score;
        }

        if (best is not { } seat)
            return false;

        SetMoveTarget(uid, seat);
        return true;
    }

    /// <summary>
    /// Visitors who sit at the same table, that is, right beside the place.
    /// </summary>
    private int CountSeated(EntityUid uid, EntityCoordinates place)
    {
        var count = 0;
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorComponent>(place, TableRange))
        {
            if (other.Owner != uid && _buckle.IsBuckled(other) && !IsInWheelchair(other))
                count++;
        }

        return count;
    }

    public VisitorStep SeatStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return VisitorStep.Failed;

        if (!_buckle.IsBuckled(uid))
            return TrySit(uid, visitor) ? VisitorStep.Running : VisitorStep.Failed;

        if (visitor.SitUntil > _timing.CurTime)
            return VisitorStep.Running;

        StandUp((uid, visitor));
        return VisitorStep.Done;
    }

    private bool TrySit(EntityUid uid, StationVisitorComponent visitor)
    {
        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(Transform(uid).Coordinates, 1.8f))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<VehicleComponent>(strap))
                continue;

            if (!TryTakeSeat(uid, strap))
                continue;

            // Company keeps people at the table.
            var company = CountSeated(uid, Transform(uid).Coordinates) > 0;
            visitor.SitUntil = _timing.CurTime + TimeSpan.FromSeconds(company ? _random.NextFloat(45f, 100f) : _random.NextFloat(20f, 45f));

            // Somebody thrown off the seat does not climb back at once.
            visitor.NextLeisure = visitor.SitUntil + SeatPause(uid);
            return true;
        }

        return false;
    }

    public bool WantsListen(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && (visitor.ListenUntil > _timing.CurTime || _timing.CurTime >= visitor.NextListen);
    }

    public bool FindJukebox(EntityUid uid)
    {
        foreach (var jukebox in _lookup.GetEntitiesInRange<JukeboxComponent>(Transform(uid).Coordinates, 6f))
        {
            if (!jukebox.Comp.Active || !jukebox.Comp.Playing)
                continue;

            SetMoveTarget(uid, jukebox.Owner);
            return true;
        }

        return false;
    }

    public VisitorStep ListenStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return VisitorStep.Failed;

        if (visitor.ListenUntil == TimeSpan.Zero)
        {
            visitor.ListenUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(20f, 50f));
            _persona.Feel(uid, "music", 8, 5f);
            if (_random.Prob(0.5f))
                _persona.Gesture(uid, "dance");
        }

        if (visitor.ListenUntil > _timing.CurTime)
            return VisitorStep.Running;

        StopListening(uid, false);
        return VisitorStep.Done;
    }

    public void StopListening(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.ListenUntil == TimeSpan.Zero)
            return;

        visitor.ListenUntil = TimeSpan.Zero;
        visitor.NextListen = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(40f, 80f));
    }

    /// <summary>
    /// Now and then an idle visitor decides to go somewhere else instead of staying here.
    /// </summary>
    private void UpdateWander(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.GlobalWander)
            return;

        if (!CanStartWander(uid, visitor))
        {
            visitor.WanderReady = false;
            return;
        }

        if (visitor.WanderReady || _timing.CurTime < visitor.NextGlobalWander || _timing.CurTime < visitor.NextDestination)
            return;

        visitor.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(15f, 40f));
        visitor.WanderReady = _random.Prob(0.5f) && !IsBeingHandled(uid);
    }

    private bool CanStartWander(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!_drives.CanLeavePlace(uid) || !_lodgers.CanGoOut(uid))
            return false;

        if (visitor.NeedsWheelchair && !IsInWheelchair(uid))
            return false;

        return !TryComp<StationVisitorMindComponent>(uid, out var mind) || mind.PauseTravelUntil <= _timing.CurTime;
    }

    private bool IsBeingHandled(EntityUid uid)
    {
        var query = EntityQueryEnumerator<ActiveDoAfterComponent, DoAfterComponent>();
        while (query.MoveNext(out _, out _, out var doAfters))
        {
            foreach (var doAfter in doAfters.DoAfters.Values)
            {
                if (doAfter.Args.Target == uid && !doAfter.Cancelled && !doAfter.Completed)
                    return true;
            }
        }

        return false;
    }

    public bool WantsWander(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor) && (visitor.WanderReady || visitor.GlobalWander);
    }

    public bool FindWander(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        if (visitor.WanderGoal is not { } goal || !Exists(goal))
        {
            if (!TryPickWanderGoal(uid, visitor, Transform(uid), out goal))
                return false;

            visitor.WanderReady = false;
            visitor.GlobalWander = true;
            visitor.WanderGoal = goal;
        }

        SetMoveTarget(uid, goal);
        return true;
    }

    public VisitorStep WanderStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.WanderGoal is not { } goal)
            return VisitorStep.Failed;

        visitor.PreviousPlace = visitor.CurrentPlace;
        visitor.CurrentPlace = goal;
        _lodgers.StartOuting(uid);
        _leisure.GetReady(uid);
        EndWander(uid, visitor, true);
        return VisitorStep.Done;
    }

    /// <summary>
    /// The trip was given up or interrupted. A place that could not be reached is left alone for a while.
    /// </summary>
    public void StopWander(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return;

        visitor.WanderReady = false;
        if (!visitor.GlobalWander)
            return;

        if (failed && visitor.WanderGoal is { } goal)
            _beacons.Avoid(uid, goal);
        EndWander(uid, visitor, false);
    }

    private void EndWander(EntityUid uid, StationVisitorComponent visitor, bool arrived)
    {
        visitor.WanderGoal = null;
        visitor.GlobalWander = false;
        visitor.NextGlobalWander = _timing.CurTime + (_lodgers.OutingPause(uid, arrived) ?? (arrived ? WanderCooldown : WanderRetry));
    }

    private bool TryPickWanderGoal(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, out EntityUid goal)
    {
        // Some know exactly what they want to do.
        if (!_needs.HearsAlert(uid) && _random.Prob(0.35f) && _leisure.TryPickFarToy(uid, toy => CanWanderTo(uid, visitor, xform, toy), out goal))
            return true;

        // A lodger goes out to use a place, and there is nothing to use in a corridor.
        if (!HasComp<LodgerComponent>(uid) && _random.Prob(0.25f) && _corridors.TryPickCorridor(uid, xform, corridor => CanWanderTo(uid, visitor, xform, corridor), out goal))
            return true;

        return TryPickBeacon(uid, xform, out goal);
    }

    private bool CanWanderTo(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, EntityUid beacon)
    {
        if (beacon == visitor.CurrentPlace || beacon == visitor.PreviousPlace || _beacons.IsAvoided(uid, beacon))
            return false;

        var place = Transform(beacon).Coordinates;
        return !_transform.InRange(xform.Coordinates, place, SamePlaceRange) && !Crowded(place);
    }

    private bool TryPickBeacon(EntityUid uid, TransformComponent xform, out EntityUid beacon)
    {
        beacon = default;
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        var station = _stations.GetOwningStation(uid, xform);
        var options = new List<EntityUid>();
        var known = new List<EntityUid>();
        var query = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var candidate, out var nav, out var beaconXform))
        {
            if (!nav.Enabled || beaconXform.MapID != xform.MapID || !_beacons.IsWanderDestination(candidate))
                continue;

            if (station != null && _stations.GetOwningStation(candidate, beaconXform) != station)
                continue;

            if (CanWanderTo(uid, visitor, xform, candidate))
                options.Add(candidate);
            else if (candidate == visitor.PreviousPlace && !_beacons.IsAvoided(uid, candidate))
                known.Add(candidate);
        }

        // With only two places on the station the previous one is still better than standing still forever.
        if (options.Count == 0)
            options = known;
        if (options.Count == 0)
            return false;

        if (_needs.HearsAlert(uid)
            && TryPickNamed(options, ["station-beacon-service", "station-beacon-bar", "station-beacon-dorms", "station-beacon-library"], out beacon))
            return true;

        // The favorite place only gets extra tickets, so any other one can still come up.
        foreach (var option in options.ToArray())
        {
            if (!_personality.IsFavorite(uid, option))
                continue;

            for (var ticket = 1; ticket < FavoriteWeight; ticket++)
                options.Add(option);
        }

        beacon = _random.Pick(options);
        return true;
    }

    private bool TryPickNamed(List<EntityUid> options, string[] names, out EntityUid beacon)
    {
        beacon = default;
        var named = new List<EntityUid>();
        foreach (var option in options)
        {
            if (TryComp<NavMapBeaconComponent>(option, out var nav) && nav.DefaultText is { } text && Array.IndexOf(names, text.ToString()) >= 0)
                named.Add(option);
        }

        if (named.Count == 0)
            return false;

        beacon = _random.Pick(named);
        return true;
    }
}
