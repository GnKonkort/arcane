using Content.Shared._Citadel.Visitors;
using Content.Shared.Damage.Components;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorBeaconSystem
{
    private const float InjuredDamage = 35f;

    /// <summary>
    /// An injury, or a visit for a missing limb, organ, or wound care. An implant is an ordinary errand.
    /// </summary>
    public bool WantsTreatment(EntityUid uid)
    {
        if (IsInjured(uid))
            return true;

        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.Need == StationVisitorNeed.Medicine
            && visitor.Task != StationVisitorTask.Implant
            && !visitor.Completed;
    }

    public bool FindTreatment(EntityUid uid)
    {
        if (!FindTrip(uid, StationVisitorBeaconPurpose.Medical))
            return false;

        if (IsInjured(uid))
            _speech.Remark(uid, "wounded");
        return true;
    }

    /// <summary>
    /// The reason for the visit that a place can solve. Desks with staff have a queue of their own. Lodgers order through the monitor and wait in their room.
    /// </summary>
    public bool WantsErrand(EntityUid uid)
    {
        return TryGetErrand(uid, out _);
    }

    public bool FindErrand(EntityUid uid)
    {
        return TryGetErrand(uid, out var purpose) && FindTrip(uid, purpose);
    }

    /// <summary>
    /// Walks to the nearest beacon that serves this purpose and did not fail recently.
    /// </summary>
    public bool FindTrip(EntityUid uid, StationVisitorBeaconPurpose purpose)
    {
        var trip = EnsureComp<StationVisitorBeaconTripComponent>(uid);
        if (trip.Beacon is not { } beacon || trip.Purpose != purpose || !Exists(beacon))
        {
            if (!TryFindBeacon(uid, Transform(uid), purpose, out beacon))
                return false;

            trip.Beacon = beacon;
            trip.Purpose = purpose;
            trip.ArrivedAt = null;
        }

        _visitors.SetMoveTarget(uid, beacon);
        return true;
    }

    public bool IsOnTrip(EntityUid uid)
    {
        return TryComp<StationVisitorBeaconTripComponent>(uid, out var trip) && trip.Beacon != null;
    }

    /// <summary>
    /// Waits at the beacon. The drive ends by itself once the need is gone. A beacon that did not help in time is avoided.
    /// </summary>
    public VisitorStep TripStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorBeaconTripComponent>(uid, out var trip)
            || trip.Beacon is not { } beacon
            || !Exists(beacon)
            || !_transform.InRange(uid, beacon, HelpRange))
            return VisitorStep.Failed;

        trip.ArrivedAt ??= _timing.CurTime;
        var wait = trip.Purpose is StationVisitorBeaconPurpose.Cafeteria or StationVisitorBeaconPurpose.Bar ? MealWait : HelpWait;
        return _timing.CurTime - trip.ArrivedAt < wait ? VisitorStep.Running : VisitorStep.Failed;
    }

    public void ClearTrip(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorBeaconTripComponent>(uid, out var trip))
            return;

        if (failed && trip.Beacon is { } beacon)
            Avoid(uid, beacon);

        trip.Beacon = null;
        trip.Purpose = StationVisitorBeaconPurpose.None;
        trip.ArrivedAt = null;
    }

    private bool IsInjured(EntityUid uid)
    {
        return TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage >= InjuredDamage;
    }

    private bool TryGetErrand(EntityUid uid, out StationVisitorBeaconPurpose purpose)
    {
        purpose = StationVisitorBeaconPurpose.None;
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Completed || HasComp<LodgerComponent>(uid))
            return false;

        purpose = visitor.Task switch
        {
            StationVisitorTask.Implant => StationVisitorBeaconPurpose.Medical,
            _ => StationVisitorBeaconPurpose.None,
        };
        return purpose != StationVisitorBeaconPurpose.None;
    }
}
