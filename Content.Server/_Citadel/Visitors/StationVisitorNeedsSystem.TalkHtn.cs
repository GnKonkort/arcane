using Content.Shared._Citadel.Visitors;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorNeedsSystem
{
    private const float TalkReach = 2.5f;

    /// <summary>
    /// Small talk ends for both sides once either visitor decides to leave.
    /// </summary>
    public bool WantsTalk(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || visitor.WanderReady
            || !TryComp<StationVisitorNeedsComponent>(uid, out var needs)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        return social.Busy || needs.TalkPartner != null || WantsCompany(needs, social);
    }

    /// <summary>
    /// A visitor that waits for its order only gets up for company that is really there.
    /// </summary>
    public bool WantsTalkWhileWaiting(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        return social.Busy || needs.TalkPartner != null || WantsCompany(needs, social) && TryFindPartner(uid, out _);
    }

    public bool FindTalkMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.Busy)
            return true;

        if (needs.TalkPartner == null && !StartTalk(uid, needs))
            return false;

        // One walks and the other waits, so they do not chase each other.
        if (needs.TalkLead
            && needs.TalkPartner is { } partner
            && Exists(partner)
            && !(_buckle.IsBuckled(uid) && _transform.InRange(uid, partner, TalkReach)))
            _visitors.SetMoveTarget(uid, partner);
        return true;
    }

    public VisitorStep TalkStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return VisitorStep.Failed;

        // The social system runs a dialogue and ends it by its own clock.
        if (social.Busy)
            return VisitorStep.Running;

        if (needs.TalkPartner is not { } partner)
            return VisitorStep.Done;

        if (!TryComp<StationVisitorNeedsComponent>(partner, out var partnerNeeds)
            || partnerNeeds.TalkPartner != uid
            || !_mobState.IsAlive(partner)
            || _social.IsOccupied(partner))
        {
            EndTalk(uid, needs);
            return VisitorStep.Done;
        }

        if (!_transform.InRange(uid, partner, TalkReach))
            return needs.TalkLead ? VisitorStep.Done : VisitorStep.Running;

        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(partner));
        if (!needs.TalkLead)
            return VisitorStep.Running;

        // The conversation itself runs in the social system, and after it the two part.
        if (!needs.Talked && _social.TryStartChat(uid, partner))
        {
            needs.Talked = true;
            return VisitorStep.Running;
        }

        EndTalk(uid, needs);
        return VisitorStep.Done;
    }

    private bool StartTalk(EntityUid uid, StationVisitorNeedsComponent needs)
    {
        if (!TryFindPartner(uid, out var partner))
            return false;

        PairTalk(needs, partner, true);
        PairTalk(partner.Comp, uid, false);
        return true;
    }

    private bool TryFindPartner(EntityUid uid, out Entity<StationVisitorNeedsComponent> partner)
    {
        partner = default;
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorComponent>(Transform(uid).Coordinates, 6f))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other) || !_drives.CanChat(other))
                continue;

            if (!TryComp<StationVisitorNeedsComponent>(other, out var otherNeeds) || otherNeeds.TalkPartner != null)
                continue;

            if (!_examine.InRangeUnOccluded(uid, other.Owner, 6f))
                continue;

            partner = (other.Owner, otherNeeds);
            return true;
        }

        return false;
    }

    private static void PairTalk(StationVisitorNeedsComponent needs, EntityUid partner, bool lead)
    {
        needs.TalkPartner = partner;
        needs.TalkLead = lead;
        needs.Talked = false;
    }

    private void EndTalk(EntityUid uid, StationVisitorNeedsComponent needs)
    {
        if (needs.TalkPartner is not { } partner)
            return;

        ClearTalk(needs);
        if (TryComp<StationVisitorNeedsComponent>(partner, out var partnerNeeds) && partnerNeeds.TalkPartner == uid)
            ClearTalk(partnerNeeds);
    }

    private void ClearTalk(StationVisitorNeedsComponent needs)
    {
        needs.TalkPartner = null;
        needs.TalkLead = false;
        needs.Talked = false;
        needs.LastCompany = _timing.CurTime;
    }
}
