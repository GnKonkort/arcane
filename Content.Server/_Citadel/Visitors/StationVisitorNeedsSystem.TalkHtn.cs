using Content.Shared._Citadel.Visitors;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorNeedsSystem
{
    public bool WantsTalk(EntityUid uid)
    {
        if (!CanRunNeeds(uid) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (needs.Choice is StationVisitorChoice.Clothes or StationVisitorChoice.Food or StationVisitorChoice.Drink or StationVisitorChoice.Rest)
            return false;

        return needs.Choice == StationVisitorChoice.Social || WantsCompany(needs, social);
    }

    public bool FindTalkMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorNeedsComponent>(uid, out var needs)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (needs.Choice != StationVisitorChoice.Social && !ChooseTalk(uid, visitor, needs, social, xform))
            return false;

        if (needs.TalkPartner is not { } partner || !Exists(partner))
            return false;

        visitor.TravelTarget = Transform(partner).Coordinates;
        _visitors.SetMoveTarget(uid, visitor.TravelTarget.Value);
        return true;
    }

    public bool TalkAct(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorNeedsComponent>(uid, out var needs)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return ContinueTalk(uid, visitor, needs, social, xform) || needs.Choice != StationVisitorChoice.Social;
    }

    public bool TalkDone(EntityUid uid)
    {
        return !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || needs.Choice != StationVisitorChoice.Social;
    }
}
