using Content.Server.NPC.HTN;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Paper;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorMindSystem
{
    public void TickLook(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || !TryComp<TransformComponent>(uid, out var xform))
            return;

        UpdateLook(uid, mind, xform);
        FinishArrival(uid, mind);
        if (TryComp<StationVisitorComponent>(uid, out var visitor)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && !visitor.Leaving
            && _timing.CurTime >= mind.NextReact)
        {
            mind.NextReact = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(3f, 6f));
            if (!TryPeople(uid, visitor, mind, social, xform))
                TryIdleGesture(uid, mind, social);
        }
    }

    public bool WantsSecurityStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving || visitor.FollowTarget != null)
            return false;

        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.Character != StationVisitorCharacter.Shy || social.Busy || social.Hostile)
            return false;

        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || _timing.CurTime < mind.NextCrowd)
            return false;

        return TryComp<TransformComponent>(uid, out var xform) && SeesSecurity(uid, xform);
    }

    public bool FindSecurityStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        mind.NextCrowd = _timing.CurTime + TimeSpan.FromSeconds(4);
        StepAway(uid, visitor, xform, 3f);
        return PublishMove(uid, visitor);
    }

    public bool WantsThreat(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving)
            return false;

        if (TryComp<StationVisitorSocialComponent>(uid, out var held)
            && (held.TalkUser != null || held.ErpPartner != null || held.Topic == "Sex" || held.WatchTarget != null))
            return false;

        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        var mind = EnsureComp<StationVisitorMindComponent>(uid);
        if (mind.AvoidUntil > _timing.CurTime)
            return true;

        return TryFindThreat(uid, social, xform, out _, out _);
    }

    public bool FindThreatMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (!TryAvoidThreat(uid, visitor, xform))
            return false;

        return PublishMove(uid, visitor);
    }

    public bool ThreatDone(EntityUid uid)
    {
        return !IsAvoidingThreat(uid);
    }

    public bool WantsDanger(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving)
            return false;

        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (mind.Activity == StationVisitorActivity.SeekingHelp && mind.ActivityUntil > _timing.CurTime && visitor.TravelTarget != null && !IsAvoidingThreat(uid))
            return true;

        return TryComp<TransformComponent>(uid, out var xform) && SeesDanger(uid, visitor, mind, social, xform);
    }

    public bool FindDangerMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (!TryLocalDanger(uid, visitor, mind, social, xform))
            return false;

        if (_needs.IsResting(uid))
            LeaveSeat(uid, visitor);

        return PublishMove(uid, visitor) || mind.Activity == StationVisitorActivity.SeekingHelp;
    }

    public bool DangerDone(EntityUid uid)
    {
        return !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || mind.Activity != StationVisitorActivity.SeekingHelp
            || _timing.CurTime >= mind.ActivityUntil;
    }

    public bool WantsArrival(EntityUid uid)
    {
        return TryComp<StationVisitorMindComponent>(uid, out var mind)
            && mind.Activity == StationVisitorActivity.Arriving
            && _timing.CurTime < mind.ActivityUntil;
    }

    public bool ArrivalDone(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return true;

        FinishArrival(uid, mind);
        return mind.Activity != StationVisitorActivity.Arriving;
    }

    public bool WantsDress(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.StoredClothes.Count > 0
            && TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null;
    }

    public bool FindDressMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (!TryDress(uid, visitor, mind, social))
            return social.StoredClothes.Count == 0;

        if (IsSeated(uid) || _needs.IsResting(uid))
            LeaveSeat(uid, visitor);

        return PublishMove(uid, visitor) || social.StoredClothes.Count == 0;
    }

    public bool DressDone(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return true;

        if (social.StoredClothes.Count == 0)
            return true;

        TryDress(uid, visitor, mind, social);
        if (visitor.TravelTarget is { } target)
            _visitors.SetMoveTarget(uid, target);
        return social.StoredClothes.Count == 0;
    }

    public bool DressNeedWalk(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.TravelTarget is { } target
            && !_transform.InRange(Transform(uid).Coordinates, target, 1.6f)
            && TryComp<StationVisitorSocialComponent>(uid, out var social)
            && social.StoredClothes.Count > 0;
    }

    public bool WantsPlasma(EntityUid uid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || humanoid.Species != "Plasmaman")
            return false;

        return !_inventory.TryGetSlotEntity(uid, "jumpsuit", out _) || !_inventory.TryGetSlotEntity(uid, "head", out _);
    }

    public bool FindPlasmaMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return TrySpeciesCare(uid, visitor, mind, social, xform) && PublishMove(uid, visitor);
    }

    public bool PlasmaDone(EntityUid uid)
    {
        return !WantsPlasma(uid)
            || (TryComp<StationVisitorMindComponent>(uid, out var mind) && _timing.CurTime >= mind.ActivityUntil);
    }

    public bool WantsInjury(EntityUid uid)
    {
        return TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage >= 35
            && TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving;
    }

    public bool FindInjuryMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return TryInjury(uid, visitor, mind, social, xform) && PublishMove(uid, visitor);
    }

    public bool InjuryDone(EntityUid uid)
    {
        return !WantsInjury(uid)
            || (TryComp<StationVisitorMindComponent>(uid, out var mind) && _timing.CurTime >= mind.ActivityUntil);
    }

    public bool WantsOrder(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.NeedKnown
            && !visitor.Completed
            && !visitor.Leaving
            && visitor.Task is StationVisitorTask.Drink or StationVisitorTask.Dish;
    }

    public bool FindOrderMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (!TryOrderWait(uid, visitor, mind, social, xform))
            return false;

        if (visitor.TravelTarget == null)
            visitor.TravelTarget = xform.Coordinates;

        return PublishMove(uid, visitor);
    }

    public bool OrderAct(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return TryOrderWait(uid, visitor, mind, social, xform);
    }

    public bool OrderDone(EntityUid uid)
    {
        return !WantsOrder(uid)
            || (TryComp<StationVisitorMindComponent>(uid, out var mind)
                && mind.Activity == StationVisitorActivity.WaitingOrder
                && _timing.CurTime >= mind.ActivityUntil);
    }

    public bool WantsEscort(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.Task == StationVisitorTask.Escort
            && !visitor.Completed
            && !visitor.Leaving;
    }

    public bool FindEscortMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        return TryEscortWait(uid, visitor, mind, xform) && PublishMove(uid, visitor);
    }

    public bool EscortDone(EntityUid uid)
    {
        return !WantsEscort(uid)
            || (TryComp<StationVisitorMindComponent>(uid, out var mind) && _timing.CurTime >= mind.ActivityUntil);
    }

    public bool WantsReading(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        if (mind.Activity == StationVisitorActivity.Reading && _timing.CurTime < mind.ActivityUntil)
            return true;

        var bookworm = StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy;
        return bookworm && _timing.CurTime >= mind.NextReading
            && TryComp<TransformComponent>(uid, out var xform)
            && _visitors.NearBeacon(uid, xform, "station-beacon-library", 6f);
    }

    public bool FindBookMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (mind.Activity == StationVisitorActivity.Reading && _timing.CurTime < mind.ActivityUntil)
        {
            visitor.TravelTarget = xform.Coordinates;
            return PublishMove(uid, visitor);
        }

        if (!TryReading(uid, visitor, mind, social, xform))
            return false;

        if (visitor.TravelTarget == null)
            visitor.TravelTarget = xform.Coordinates;

        return PublishMove(uid, visitor);
    }

    public bool ReadAct(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<TransformComponent>(uid, out var xform))
            return false;

        if (mind.Activity == StationVisitorActivity.Reading)
            return true;

        return TryReading(uid, visitor, mind, social, xform) && mind.Activity == StationVisitorActivity.Reading;
    }

    public bool ReadDone(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return true;

        if (mind.Activity != StationVisitorActivity.Reading)
            return true;

        if (_timing.CurTime < mind.ActivityUntil)
        {
            if (!_buckle.IsBuckled(uid) && TryComp<StationVisitorComponent>(uid, out var visitor) && TryComp<TransformComponent>(uid, out var xform))
                TrySitNearby(uid, visitor, xform);
            return false;
        }

        mind.Activity = StationVisitorActivity.None;
        return true;
    }

    private void FinishArrival(EntityUid uid, StationVisitorMindComponent mind)
    {
        if (mind.Activity != StationVisitorActivity.Arriving || _timing.CurTime < mind.ActivityUntil)
            return;

        mind.Activity = StationVisitorActivity.None;
        mind.ArrivalNoted = true;
        _ = uid;
    }

    private bool SeesSecurity(EntityUid uid, TransformComponent xform)
    {
        foreach (var person in _lookup.GetEntitiesInRange<ActorComponent>(xform.Coordinates, 5f))
        {
            if (!_idCard.TryFindIdCard(person.Owner, out var card))
                continue;

            var title = card.Comp.LocalizedJobTitle ?? string.Empty;
            if (title.Contains("Security", StringComparison.OrdinalIgnoreCase) || title.Contains("Офицер", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        _ = uid;
        return false;
    }

    private bool SeesDanger(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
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

        _ = visitor;
        _ = mind;
        return false;
    }

    private bool PublishMove(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.TravelTarget is not { } target)
            return false;

        _visitors.SetMoveTarget(uid, target);
        return true;
    }
}
