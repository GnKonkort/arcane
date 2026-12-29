using Content.Shared._Citadel.Visitors;

namespace Content.Server._Citadel.Visitors;

public sealed partial class LodgerMonitorSystem
{
    public bool FindLodgerMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (!HoldInRoom(uid, visitor, xform) && !HoldGuest(uid, visitor, xform))
            return false;

        var target = visitor.TravelTarget ?? xform.Coordinates;
        _visitors.SetMoveTarget(uid, target);
        return true;
    }

    public bool LodgerAct(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return HoldInRoom(uid, visitor, xform) || HoldGuest(uid, visitor, xform);
    }
}
