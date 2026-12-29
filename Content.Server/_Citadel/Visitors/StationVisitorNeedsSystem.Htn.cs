using Content.Server.NPC.HTN;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle.Components;
using Content.Shared.VendingMachines;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorNeedsSystem
{
    public bool CanRunNeeds(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving || visitor.FollowTarget != null)
            return false;

        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.Hostile || social.Busy)
            return false;

        return true;
    }

    public bool WantsClothesBranch(EntityUid uid)
    {
        if (!CanRunNeeds(uid) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return false;

        if (needs.Choice is StationVisitorChoice.Food or StationVisitorChoice.Drink or StationVisitorChoice.Rest)
            return false;

        return needs.Choice == StationVisitorChoice.Clothes || NeedsClothes(uid);
    }

    public bool WantsMealBranch(EntityUid uid)
    {
        if (!CanRunNeeds(uid) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return false;

        if (needs.Choice == StationVisitorChoice.Clothes || NeedsClothes(uid) && needs.Choice != StationVisitorChoice.Food && needs.Choice != StationVisitorChoice.Drink)
            return false;

        if (needs.BoughtItem != null || needs.Choice is StationVisitorChoice.Food or StationVisitorChoice.Drink)
            return true;

        return (WantsFood(uid) || WantsDrink(uid)) && CanStartMeal(uid, needs);
    }

    public bool WantsRestBranch(EntityUid uid)
    {
        if (!CanRunNeeds(uid) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return false;

        if (needs.Choice is StationVisitorChoice.Clothes or StationVisitorChoice.Food or StationVisitorChoice.Drink)
            return false;

        if (needs.Choice == StationVisitorChoice.Rest)
            return true;

        return TryComp<StationVisitorSocialComponent>(uid, out var social) && WantsRest(uid, needs, social);
    }

    public bool HtnFindClothes(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        var started = TryClothes(uid, visitor, needs, social, Transform(uid));
        if (visitor.TravelTarget == null)
            visitor.TravelTarget = Transform(uid).Coordinates;
        _visitors.SetMoveTarget(uid, visitor.TravelTarget.Value);
        return started || !NeedsClothes(uid);
    }

    public bool HtnWearClothes(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorNeedsComponent>(uid, out var needs)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (!NeedsClothes(uid))
            return true;

        ContinueClothes(uid, visitor, needs, social, Transform(uid));
        if (!NeedsClothes(uid))
            return true;

        if (visitor.TravelTarget is { } target && !_transform.InRange(Transform(uid).Coordinates, target, 1.6f))
            _visitors.SetMoveTarget(uid, target);

        return false;
    }

    public bool ClothesNeedWalk(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.TravelTarget is { } target
            && !_transform.InRange(Transform(uid).Coordinates, target, 1.6f);
    }

    public bool HtnFindMeal(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (needs.BoughtItem != null || needs.Machine != null)
        {
            visitor.TravelTarget ??= Transform(uid).Coordinates;
            _visitors.SetMoveTarget(uid, visitor.TravelTarget.Value);
            return true;
        }

        if (!ChooseFood(uid, visitor, needs, social, Transform(uid)))
            return false;

        visitor.TravelTarget ??= Transform(uid).Coordinates;
        _visitors.SetMoveTarget(uid, visitor.TravelTarget.Value);
        return true;
    }

    public bool HtnVendMeal(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (needs.BoughtItem != null)
            return true;

        if (needs.Machine is not { } machine || !Exists(machine))
            return false;

        var continued = ContinueTrip(uid, visitor, needs, social, machine);
        if (visitor.TravelTarget is { } target && !_transform.InRange(Transform(uid).Coordinates, target, 1.6f))
            _visitors.SetMoveTarget(uid, target);
        return continued;
    }

    public bool MealNeedWalk(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor.TravelTarget is { } target
            && !_transform.InRange(Transform(uid).Coordinates, target, 1.6f);
    }

    public bool MealReady(EntityUid uid)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.BoughtItem != null;
    }

    public bool HtnEat(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (needs.BoughtItem is not { } item || TerminatingOrDeleted(item))
            return !WantsFood(uid) && !WantsDrink(uid);

        return ContinueMeal(uid, visitor, needs, social, item) || (!WantsFood(uid) && !WantsDrink(uid));
    }

    public bool HtnFindChair(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (needs.Chair != null)
            return true;

        return ChooseRest(uid, visitor, needs, social, Transform(uid));
    }

    public bool HtnRestDone(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return true;

        if (needs.Choice != StationVisitorChoice.Rest)
            return true;

        if (!TryComp<BuckleComponent>(uid, out var buckle) || !buckle.Buckled)
            return false;

        if (needs.RestUntil == TimeSpan.Zero)
            StartRestClock(visitor, needs);

        if (_timing.CurTime < needs.RestUntil)
            return false;

        _buckle.TryUnbuckle(uid, uid, popup: false);
        visitor.SitUntil = TimeSpan.Zero;
        needs.StandingSince = _timing.CurTime;
        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
            ClearTrip(uid, visitor, social);
        return true;
    }

}
