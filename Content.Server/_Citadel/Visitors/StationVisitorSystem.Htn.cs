using Content.Goobstation.Shared.Vehicles;
using Content.Server.NPC.HTN;
using Content.Server.Shuttles.Components;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle.Components;
using Robust.Shared.Map;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorSystem
{
    public void SetMoveTarget(EntityUid uid, EntityCoordinates target)
    {
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            visitor.TravelTarget = target;

        if (TryComp<HTNComponent>(uid, out var htn))
        {
            htn.Enabled = true;
            htn.Blackboard.SetValue("VisitorMoveTarget", target);
        }
    }

    public bool WantsLeisureSit(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null
            && !visitor.NeedsWheelchair
            && visitor.SitUntil <= _timing.CurTime
            && _timing.CurTime >= visitor.NextLeisure
            && !_buckle.IsBuckled(uid);
    }

    public bool FindLeisureChair(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        visitor.NextLeisure = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(8f, 16f));
        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(xform.Coordinates, 3.5f))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<Content.Goobstation.Shared.Vehicles.VehicleComponent>(strap))
                continue;

            SetMoveTarget(uid, Transform(strap).Coordinates);
            return true;
        }

        return false;
    }

    public bool LeisureSit(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return TrySit(uid, visitor, xform);
    }

    public bool LeisureSitDone(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return true;

        if (visitor.SitUntil > _timing.CurTime)
            return false;

        if (_buckle.IsBuckled(uid) && visitor.SitUntil != TimeSpan.Zero)
        {
            _buckle.TryUnbuckle(uid, uid, popup: false);
            visitor.SitUntil = TimeSpan.Zero;
            visitor.NextLeisure = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(20f, 40f));
        }

        return true;
    }

    public bool WantsListen(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.ListenUntil <= _timing.CurTime
            && _timing.CurTime >= visitor.NextListen;
    }

    public bool FindJukebox(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        TryListen(uid, visitor, xform);
        if (visitor.TravelTarget is not { } target)
            return false;

        SetMoveTarget(uid, target);
        return true;
    }

    public bool ListenDone(EntityUid uid)
    {
        return !TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.ListenUntil <= _timing.CurTime;
    }

    public bool FindWander(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        UpdateDestination(uid, visitor, xform);
        if (visitor.TravelTarget is not { } target)
            return false;

        SetMoveTarget(uid, target);
        return true;
    }

    public bool WantsDisembark(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null
            && TryComp<TransformComponent>(uid, out var xform)
            && xform.GridUid != null
            && HasComp<Content.Server.Shuttles.Components.ArrivalsShuttleComponent>(xform.GridUid.Value)
            && !HasComp<Content.Shared.Shuttles.Components.FTLComponent>(xform.GridUid.Value);
    }

    public bool FindDisembark(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform) || xform.GridUid == null)
            return false;

        if (!TryComp<Content.Server.Shuttles.Components.ArrivalsShuttleComponent>(xform.GridUid.Value, out var shuttle))
            return false;

        if (!TryPickSpawn(xform.MapID, shuttle.Station, out var coords) && !TryPickBeacon(uid, xform, out coords))
            return false;

        SetMoveTarget(uid, coords);
        return true;
    }

    public bool WantsWheelchair(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.NeedsWheelchair
            && !visitor.Leaving
            && !IsInWheelchair(uid);
    }

    public bool FindWheelchair(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        EntityUid? closest = null;
        var closestDist = float.MaxValue;
        var chairs = EntityQueryEnumerator<VehicleComponent, TransformComponent>();
        while (chairs.MoveNext(out var chair, out var vehicle, out var chairXform))
        {
            if (MetaData(chair).EntityPrototype?.ID is not ("VehicleWheelchair" or "VehicleHoverchair"))
                continue;

            if (vehicle.Driver != null || chairXform.MapID != xform.MapID)
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, chairXform.Coordinates, out var dist) || dist >= closestDist)
                continue;

            closest = chair;
            closestDist = dist;
        }

        if (closest == null)
            return false;

        if (closestDist <= 1.4f)
        {
            StandUp((uid, visitor));
            _buckle.TryBuckle(uid, uid, closest.Value, popup: false);
            return false;
        }

        SetMoveTarget(uid, Transform(closest.Value).Coordinates);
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

    public bool WantsWatchLeave(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.TravelTarget != null
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.WatchTarget == null
            && social.NextWatchAllowed > _timing.CurTime
            && !_social.IsHeld(uid);
    }

    public bool FindWatchLeave(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.TravelTarget is not { } target)
            return false;

        SetMoveTarget(uid, target);
        return true;
    }
}
