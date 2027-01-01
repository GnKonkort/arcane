using Content.Shared._Citadel.Visitors;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed partial class LodgerMonitorSystem
{
    /// <summary>
    /// A lodger with nothing else to do goes back to its room. Inside it idles, rests, and talks like any other visitor.
    /// After a walk it first spends some time where it came.
    /// </summary>
    public bool WantsRoom(EntityUid uid)
    {
        return TryComp<LodgerComponent>(uid, out var lodger)
            && (_timing.CurTime >= lodger.AwayUntil || _visitors.IsStationInDanger(uid))
            && !_orders.IsDining(uid)
            && _rooms.ContainsKey(lodger.Monitor)
            && !IsInRoom(uid, lodger.Monitor);
    }

    /// <summary>
    /// A lodger leaves for a walk only from its own room and never from a guest. Its place stays taken meanwhile.
    /// </summary>
    public bool CanGoOut(EntityUid uid)
    {
        return !TryComp<LodgerComponent>(uid, out var lodger)
            || IsInRoom(uid, lodger.Monitor) && !HostingGuest(uid) && !_visitors.IsStationInDanger(uid);
    }

    /// <summary>
    /// The lodger came to the place it walked to and stays there for a while.
    /// </summary>
    public void StartOuting(EntityUid uid)
    {
        if (TryComp<LodgerComponent>(uid, out var lodger))
            lodger.AwayUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 120f));
    }

    /// <summary>
    /// How long a lodger waits before the next walk. Null for a visitor without a room.
    /// </summary>
    public TimeSpan? OutingPause(EntityUid uid, bool arrived)
    {
        if (!HasComp<LodgerComponent>(uid))
            return null;

        return arrived ? TimeSpan.FromMinutes(_random.NextFloat(7f, 10f)) : TimeSpan.FromMinutes(3);
    }

    public bool FindRoomMove(EntityUid uid)
    {
        if (!TryComp<LodgerComponent>(uid, out var lodger) || !TryStandingSpot(lodger.Monitor, out var spot))
            return false;

        _visitors.SetMoveTarget(uid, spot);
        return true;
    }

    public VisitorStep RoomStep(EntityUid uid)
    {
        return WantsRoom(uid) ? VisitorStep.Failed : VisitorStep.Done;
    }

    public bool WantsVisit(EntityUid uid)
    {
        return _guests.TryGetValue(uid, out var visit)
            && _timing.CurTime < visit.Until
            && _rooms.ContainsKey(visit.Monitor)
            && Exists(visit.Host)
            && IsInRoom(visit.Host, visit.Monitor);
    }

    public bool FindVisitMove(EntityUid uid)
    {
        if (!_guests.TryGetValue(uid, out var visit) || !TryStandingSpot(visit.Monitor, out var spot))
            return false;

        if (!IsInRoom(uid, visit.Monitor))
            _visitors.SetMoveTarget(uid, spot);
        return true;
    }

    public VisitorStep VisitStep(EntityUid uid)
    {
        if (!WantsVisit(uid) || !_guests.TryGetValue(uid, out var visit) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return VisitorStep.Done;

        if (!IsInRoom(uid, visit.Monitor))
            return VisitorStep.Failed;

        if (!visit.Arrived)
        {
            visit.Arrived = true;
            visit.Until = _timing.CurTime + GuestStay;
        }

        TryGuestRest(uid, visitor, visit.Monitor);
        if (_timing.CurTime >= visit.NextChat)
        {
            visit.NextChat = _timing.CurTime + TimeSpan.FromSeconds(_social.TryStartChat(visit.Host, uid) ? 30 : 5);
        }

        return VisitorStep.Running;
    }

    public void StopVisit(EntityUid uid, bool failed)
    {
        EndGuest(uid);
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            _visitors.StandUp((uid, visitor));
    }
}
