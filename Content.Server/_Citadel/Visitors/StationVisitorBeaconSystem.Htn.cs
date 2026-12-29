using Content.Shared._Citadel.Visitors;
using Robust.Shared.Map;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorBeaconSystem
{
    public bool FindBeaconMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (visitor.Leaving || visitor.FollowTarget != null)
        {
            ClearTrip(uid);
            return false;
        }

        var trip = EnsureComp<StationVisitorBeaconTripComponent>(uid);
        if (trip.Beacon is { } current && Exists(current))
        {
            if (visitor.TravelTarget is { } helpTarget && _transform.InRange(uid, current, ArriveRange))
                _visitors.SetMoveTarget(uid, helpTarget);
            else
                _visitors.SetMoveTarget(uid, Transform(current).Coordinates);
            return true;
        }

        if (_timing.CurTime < trip.NextPurposeCheck)
            return false;

        trip.NextPurposeCheck = _timing.CurTime + TimeSpan.FromSeconds(4);
        if (!TryChoosePurpose(uid, visitor, out var purpose) || !TryFindBeacon(uid, xform, purpose, out var beacon))
            return false;

        trip.Beacon = beacon;
        trip.Purpose = purpose;
        trip.ArrivedAt = null;
        _visitors.SetMoveTarget(uid, Transform(beacon).Coordinates);
        return true;
    }

    public bool BeaconArrived(EntityUid uid)
    {
        if (!TryComp<StationVisitorBeaconTripComponent>(uid, out var trip) || trip.Beacon is not { } beacon || !Exists(beacon))
            return false;

        return _transform.InRange(uid, beacon, ArriveRange);
    }

    public bool BeaconHelp(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorBeaconTripComponent>(uid, out var trip)
            || trip.Beacon is not { } beacon
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (trip.ArrivedAt == null)
        {
            trip.ArrivedAt = _timing.CurTime;
            trip.DamageOnArrival = TryComp<Content.Shared.Damage.Components.DamageableComponent>(uid, out var damage) ? damage.TotalDamage.Float() : 0f;
        }

        if (!TryHelp(uid, visitor, trip, xform, beacon))
            return false;

        ClearTrip(uid);
        return true;
    }

    public bool BeaconWaitDone(EntityUid uid)
    {
        if (!TryComp<StationVisitorBeaconTripComponent>(uid, out var trip) || trip.Beacon is not { } beacon)
            return true;

        if (trip.ArrivedAt == null || _timing.CurTime - trip.ArrivedAt < HelpWait)
            return false;

        trip.AvoidUntil[beacon] = _timing.CurTime + AvoidTime;
        ClearTrip(uid);
        return true;
    }
}
