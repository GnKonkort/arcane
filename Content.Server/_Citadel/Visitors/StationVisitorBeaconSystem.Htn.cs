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
    /// The reason for the visit that a desk can solve. Lodgers order through the monitor and wait in their room.
    /// </summary>
    public bool WantsErrand(EntityUid uid)
    {
        return TryGetErrand(uid, out _);
    }

    public bool FindErrand(EntityUid uid)
    {
        return TryGetErrand(uid, out var purpose) && FindTrip(uid, purpose);
    }

    public bool WantsReading(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        return (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy)
            && _timing.CurTime >= mind.NextReading;
    }

    public bool FindReading(EntityUid uid)
    {
        var trip = EnsureComp<StationVisitorBeaconTripComponent>(uid);
        if (trip.ArrivedAt == null)
            return FindTrip(uid, StationVisitorBeaconPurpose.Library);

        if (trip.Beacon is not { } beacon || !TryFindBook(uid, beacon, out var place))
            return false;

        _visitors.SetMoveTarget(uid, place);
        return true;
    }

    public VisitorStep ReadingStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || !TryComp<StationVisitorBeaconTripComponent>(uid, out var trip))
            return VisitorStep.Failed;

        if (mind.Activity == StationVisitorActivity.Reading)
        {
            _mind.TrySitNearby(uid);
            if (_timing.CurTime < mind.ActivityUntil)
                return VisitorStep.Running;

            mind.NextReading = _timing.CurTime + TimeSpan.FromMinutes(2);
            return VisitorStep.Done;
        }

        // The first arrival is at the beacon. The next plan walks to the book itself.
        if (trip.ArrivedAt == null)
        {
            trip.ArrivedAt = _timing.CurTime;
            return VisitorStep.Done;
        }

        if (trip.Beacon is not { } beacon || !TryFindBook(uid, beacon, out var place) || !_transform.InRange(uid, place, 1.8f))
            return VisitorStep.Failed;

        var book = HasBookTag(place) ? place : TakeShelfBook(place);
        if (book == null || !_inventory.IsHolding(uid, book.Value) && !_inventory.TryPickupLoose(uid, book.Value))
            return VisitorStep.Failed;

        mind.Activity = StationVisitorActivity.Reading;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(28);
        return VisitorStep.Running;
    }

    public void StopReading(EntityUid uid, bool failed)
    {
        ClearTrip(uid, failed);
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || mind.Activity != StationVisitorActivity.Reading)
            return;

        mind.Activity = StationVisitorActivity.None;
        _inventory.StowHeldItems(uid);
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
            StationVisitorTask.Write => StationVisitorBeaconPurpose.HopDesk,
            StationVisitorTask.Produce => StationVisitorBeaconPurpose.RndDesk,
            StationVisitorTask.Implant => StationVisitorBeaconPurpose.Medical,
            _ => StationVisitorBeaconPurpose.None,
        };
        return purpose != StationVisitorBeaconPurpose.None;
    }

    private bool TryFindBook(EntityUid uid, EntityUid beacon, out EntityUid place)
    {
        place = default;
        if (FindLooseBook(Transform(uid)) is not { } book)
            return TryGetShelf(beacon, out place);

        place = book;
        return true;
    }
}
