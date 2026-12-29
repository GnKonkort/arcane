using Content.Shared._Citadel.Visitors;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorPersonalitySystem
{
    public bool CanAct(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && !social.Busy
            && !social.Hostile
            && _mobState.IsAlive(uid);
    }

    public bool WantsFlee(EntityUid uid)
    {
        if (!CanAct(uid) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.FleeUntil > _timing.CurTime)
            return true;

        return social.Character == StationVisitorCharacter.Shy && !social.Horny && SeesExposure(uid);
    }

    public bool FindFleeMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (!TryFleeExposure(uid, visitor, social, xform) || visitor.TravelTarget is not { } target)
            return false;

        WriteMove(uid, target);
        return true;
    }

    public bool FleeDone(EntityUid uid)
    {
        return !TryComp<StationVisitorSocialComponent>(uid, out var social) || social.FleeUntil <= _timing.CurTime;
    }

    public bool WantsAlcohol(EntityUid uid)
    {
        return CanAct(uid)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic)
            && _timing.CurTime >= social.NextPersonality;
    }

    public bool FindAlcoholMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        social.NextPersonality = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(10f, 18f));
        if (!TryAlcohol(uid, visitor, social, xform))
            return false;

        if (visitor.TravelTarget == null)
            visitor.TravelTarget = xform.Coordinates;

        WriteMove(uid, visitor.TravelTarget.Value);
        return true;
    }

    public bool AlcoholAct(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.PersonalityTarget is { } pending && Exists(pending))
            return ContinuePending(uid, visitor, social, pending);

        return true;
    }

    public bool WantsCollect(EntityUid uid)
    {
        return CanAct(uid)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && (social.PersonalityTarget != null || _timing.CurTime >= social.NextPersonality);
    }

    public bool FindCollectMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (social.PersonalityTarget is { } pending && Exists(pending))
        {
            visitor.TravelTarget = Transform(pending).Coordinates;
            WriteMove(uid, visitor.TravelTarget.Value);
            return true;
        }

        TryCollectItems(uid, visitor, social, xform);
        _inventory.StowHeldItems(uid);
        if (social.PersonalityTarget == null || visitor.TravelTarget is not { } target)
            return false;

        WriteMove(uid, target);
        return true;
    }

    public bool CollectAct(EntityUid uid)
    {
        return AlcoholAct(uid);
    }

    public bool WantsMasturbate(EntityUid uid)
    {
        return CanAct(uid)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.Horny
            && _timing.CurTime >= social.NextPersonality
            && TryComp<TransformComponent>(uid, out var xform)
            && IsAlone(uid, xform);
    }

    public bool DoMasturbate(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        social.NextPersonality = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(10f, 18f));
        return _random.Prob(0.18f) && TryMasturbate(uid, visitor);
    }

    public bool WantsGraffiti(EntityUid uid)
    {
        return CanAct(uid)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.Character == StationVisitorCharacter.Aggressive
            && _timing.CurTime >= social.NextPersonality;
    }

    public bool DoGraffiti(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        social.NextPersonality = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(10f, 18f));
        return _random.Prob(0.22f) && TryGraffiti(uid, visitor, xform);
    }

    private bool SeesExposure(EntityUid uid)
    {
        if (!TryComp<TransformComponent>(uid, out var xform))
            return false;

        foreach (var other in _lookup.GetEntitiesInRange<Content.Shared.Humanoid.HumanoidAppearanceComponent>(xform.Coordinates, 7f))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other) || !CanSee(uid, xform, other.Owner))
                continue;

            if (StationVisitorExposure.IntimateVisible(other.Owner, EntityManager))
                return true;
        }

        return false;
    }

    private void WriteMove(EntityUid uid, EntityCoordinates target)
    {
        if (TryComp<Content.Server.NPC.HTN.HTNComponent>(uid, out var htn))
            htn.Blackboard.SetValue("VisitorMoveTarget", target);
    }
}
