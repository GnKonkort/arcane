using Content.Shared._Citadel.Visitors;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorPersonalitySystem
{
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;

    public bool WantsFlee(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.FleeUntil > _timing.CurTime)
            return true;

        return social.Character == StationVisitorCharacter.Shy && !social.Horny && SeesExposure(uid);
    }

    public bool FindFleeMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.FleeUntil <= _timing.CurTime)
        {
            social.FleeUntil = _timing.CurTime + TimeSpan.FromSeconds(16);
            _speech.React(uid, "flee");
        }

        _visitors.SetMoveTarget(uid, Transform(uid).Coordinates.Offset(_random.NextVector2(4f, 7f)));
        return true;
    }

    public VisitorStep FleeStep(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) && social.FleeUntil > _timing.CurTime
            ? VisitorStep.Running
            : VisitorStep.Done;
    }

    public bool WantsAlcohol(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic))
            return false;

        return social.PersonalityTarget is { } target
            ? Exists(target) && IsAlcohol(target)
            : _timing.CurTime >= social.NextPersonality;
    }

    public bool FindAlcoholMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.PersonalityTarget == null && !TryAlcohol(uid, social, Transform(uid)))
            return false;

        return WalkToPending(uid, social);
    }

    public bool WantsCollect(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && (social.PersonalityTarget != null || _timing.CurTime >= social.NextPersonality);
    }

    public bool FindCollectMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        _inventory.StowHeldItems(uid);
        if (social.PersonalityTarget == null)
            TryCollectItems(uid, social, Transform(uid));

        return social.PersonalityTarget != null && WalkToPending(uid, social);
    }

    private bool WalkToPending(EntityUid uid, StationVisitorSocialComponent social)
    {
        DelayPersonality(social);
        if (social.PersonalityTarget is not { } target)
            return true;

        if (!_needs.IsLoose(target))
        {
            social.PersonalityTarget = null;
            return false;
        }

        _visitors.SetMoveTarget(uid, target);
        return true;
    }

    public VisitorStep PendingStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.PersonalityTarget is not { } target)
            return VisitorStep.Done;

        if (!Exists(target) || !_transform.InRange(uid, target, 1.6f))
            return VisitorStep.Failed;

        social.PersonalityTarget = null;
        if (!_inventory.TryPickupLoose(uid, target))
        {
            _needs.NoteFailed(uid, target);
            return VisitorStep.Failed;
        }

        if (!IsAlcohol(target) || !StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic) || !TryDrink(uid, target))
            _inventory.TryStow(uid, target);

        return VisitorStep.Done;
    }

    /// <summary>
    /// Forgets an item the visitor did not get to, so it does not walk to the same one again right away.
    /// </summary>
    public void DropPending(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.PersonalityTarget is not { } target)
            return;

        if (failed)
            _needs.NoteFailed(uid, target);
        social.PersonalityTarget = null;
    }

    public bool WantsMasturbate(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.Horny
            && _timing.CurTime >= social.NextPersonality
            && IsAlone(uid, Transform(uid));
    }

    public VisitorStep MasturbateStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !_random.Prob(0.18f) || !TryMasturbate(uid))
            return VisitorStep.Failed;

        DelayPersonality(social);
        return VisitorStep.Done;
    }

    public bool WantsGraffiti(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.Character == StationVisitorCharacter.Aggressive
            && _timing.CurTime >= social.NextPersonality;
    }

    public VisitorStep GraffitiStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !_random.Prob(0.22f) || !TryGraffiti(Transform(uid)))
            return VisitorStep.Failed;

        DelayPersonality(social);
        return VisitorStep.Done;
    }

    private void DelayPersonality(StationVisitorSocialComponent social)
    {
        social.NextPersonality = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(10f, 18f));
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
}
