using Content.Shared._Citadel.Visitors;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Robust.Shared.Player;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorMindSystem
{
    public void TickLook(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || !TryComp<TransformComponent>(uid, out var xform))
            return;

        UpdateLook(uid, mind, xform);
        FinishArrival(mind);
        if (TryComp<StationVisitorComponent>(uid, out var visitor)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && !visitor.Leaving
            && _timing.CurTime >= mind.NextReact)
        {
            mind.NextReact = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(3f, 6f));
            if (_speech.CanSmallTalk(uid))
                TryIdleGesture(uid, mind, social);
        }
    }

    public bool WantsSecurityStep(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.Character == StationVisitorCharacter.Shy
            && TryComp<StationVisitorMindComponent>(uid, out var mind)
            && _timing.CurTime >= mind.NextCrowd
            && SeesSecurity(Transform(uid));
    }

    public bool FindSecurityStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        mind.NextCrowd = _timing.CurTime + TimeSpan.FromSeconds(15);
        StepAway(uid, visitor, Transform(uid), 3f);
        return true;
    }

    public bool WantsThreat(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || IsWithSomeone(social))
            return false;

        return IsAvoidingThreat(uid) || TryFindThreat(uid, social, Transform(uid), out _, out _);
    }

    public bool FindThreatMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        EnsureComp<StationVisitorMindComponent>(uid).NextDangerMove = TimeSpan.Zero;
        return TryAvoidThreat(uid, visitor, Transform(uid)) && visitor.TravelTarget != null;
    }

    public bool WantsDanger(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) && SeesDanger(uid, social, Transform(uid));
    }

    public bool FindDangerMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        mind.NextDangerMove = TimeSpan.Zero;
        return TryLocalDanger(uid, visitor, mind, social, Transform(uid)) && visitor.TravelTarget != null;
    }

    public bool WantsArrival(EntityUid uid)
    {
        return TryComp<StationVisitorMindComponent>(uid, out var mind)
            && mind.Activity == StationVisitorActivity.Arriving
            && _timing.CurTime < mind.ActivityUntil;
    }

    public VisitorStep ArrivalStep(EntityUid uid)
    {
        return WantsArrival(uid) ? VisitorStep.Running : VisitorStep.Done;
    }

    public bool WantsDress(EntityUid uid)
    {
        if (TryComp<StationVisitorHygieneComponent>(uid, out var hygiene) && (hygiene.HeldClothes.Count > 0 || hygiene.InMachine.Count > 0))
            return false;

        return TryComp<StationVisitorSocialComponent>(uid, out var social) && social.StoredClothes.Count > 0;
    }

    public bool FindDressMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        TryDress(uid, social);
        return true;
    }

    /// <summary>
    /// Puts on what lies within reach. A piece farther away becomes the next walk, so the drive plans again.
    /// </summary>
    public VisitorStep DressStep(EntityUid uid)
    {
        return FindDressMove(uid) ? VisitorStep.Done : VisitorStep.Failed;
    }

    public bool WantsPlasma(EntityUid uid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || humanoid.Species != "Plasmaman")
            return false;

        return !_inventory.TryGetSlotEntity(uid, "jumpsuit", out _) || !_inventory.TryGetSlotEntity(uid, "head", out _);
    }

    public bool FindPlasmaMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        if (_speech.Urgent(uid, "plasma"))
            _chat.TryEmoteWithChat(uid, "Scream", ignoreActionBlocker: true);

        if (!_visitors.TryBeacon(uid, Transform(uid), "station-beacon-service", out var coords))
            return false;

        _visitors.SetMoveTarget(uid, coords);
        return true;
    }

    public VisitorStep PlasmaStep(EntityUid uid)
    {
        return WantsPlasma(uid) ? VisitorStep.Running : VisitorStep.Done;
    }

    public bool WantsEscort(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.Task == StationVisitorTask.Escort
            && !visitor.Completed;
    }

    public bool FindEscortMove(EntityUid uid)
    {
        var xform = Transform(uid);
        if (!_visitors.TryBeacon(uid, xform, "station-beacon-docking-arm", out var coords)
            && !_visitors.TryBeacon(uid, xform, "station-beacon-evac", out coords))
            return false;

        _visitors.SetMoveTarget(uid, coords);
        return true;
    }

    public VisitorStep EscortStep(EntityUid uid)
    {
        return WantsEscort(uid) ? VisitorStep.Running : VisitorStep.Done;
    }

    /// <summary>
    /// A player talks to the visitor, or the visitor is in or near an intimate act, and does not run from danger on its own.
    /// </summary>
    private static bool IsWithSomeone(StationVisitorSocialComponent social)
    {
        return social.TalkUser != null || social.ErpPartner != null || social.Topic == "Sex" || social.WatchTarget != null;
    }

    private void FinishArrival(StationVisitorMindComponent mind)
    {
        if (mind.Activity != StationVisitorActivity.Arriving || _timing.CurTime < mind.ActivityUntil)
            return;

        mind.Activity = StationVisitorActivity.None;
        mind.ArrivalNoted = true;
    }

    private bool SeesSecurity(TransformComponent xform)
    {
        foreach (var person in _lookup.GetEntitiesInRange<ActorComponent>(xform.Coordinates, 5f))
        {
            if (!_idCard.TryFindIdCard(person.Owner, out var card))
                continue;

            var title = card.Comp.LocalizedJobTitle ?? string.Empty;
            if (title.Contains("Security", StringComparison.OrdinalIgnoreCase) || title.Contains("Офицер", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private bool SeesDanger(EntityUid uid, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (TryComp<Content.Shared.Atmos.Components.FlammableComponent>(uid, out var burning) && burning.OnFire)
            return true;

        foreach (var other in _lookup.GetEntitiesInRange<Content.Shared.Atmos.Components.FlammableComponent>(xform.Coordinates, 3f))
        {
            if (other.Comp.OnFire && other.Owner != uid)
                return true;
        }

        var air = _atmosphere.GetTileMixture((uid, xform), excite: false);
        if (air == null || air.Pressure < Content.Shared.Atmos.Atmospherics.HazardLowPressure || air.Temperature > Content.Shared.Atmos.Atmospherics.T0C + 60f || air.Temperature < Content.Shared.Atmos.Atmospherics.T0C - 20f)
            return true;

        foreach (var corpse in _lookup.GetEntitiesInRange<MobStateComponent>(xform.Coordinates, 5f))
        {
            if (corpse.Owner != uid && corpse.Comp.CurrentState == Content.Shared.Mobs.MobState.Dead && social.Character == StationVisitorCharacter.Shy)
                return true;
        }

        return false;
    }
}
