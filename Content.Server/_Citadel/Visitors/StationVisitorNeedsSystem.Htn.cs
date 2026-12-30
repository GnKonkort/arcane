using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.VendingMachines;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorNeedsSystem
{
    private const float VendorReach = 2.8f;
    private const float FoodSight = 5f;
    private const float PickupReach = 1.8f;

    public bool WantsMeal(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return false;

        return needs.BoughtItem != null
            || _orders.TryGetServed(uid, out _)
            || CanStartMeal(uid, needs) && (WantsSource(uid, true) || WantsSource(uid, false));
    }

    /// <summary>
    /// True when the visitor should go and get something. An open order of this kind already takes care of it,
    /// and while one order is open only another one nearby is worth getting up for.
    /// </summary>
    private bool WantsSource(EntityUid uid, bool drink)
    {
        if (_orders.HasOpen(uid, drink))
            return false;

        var needed = drink ? WantsDrink(uid) : WantsFood(uid);
        if (needed && !_orders.HasOpen(uid))
            return true;

        return (needed || _orders.WantsVisitOrder(uid, drink)) && _orders.TryFindMonitor(uid, drink, out _);
    }

    /// <summary>
    /// The stronger of hunger and thirst goes first. The other one is served when nothing answers the first.
    /// </summary>
    public bool FindMeal(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (needs.BoughtItem != null)
            return true;

        if (_orders.TryGetServed(uid, out var served))
        {
            TakeMeal(needs, served);
            return true;
        }

        if (needs.MealItem is { } seen && IsLoose(seen))
        {
            _visitors.SetMoveTarget(uid, seen);
            return true;
        }

        needs.MealItem = null;

        // The need may have passed since the last bite. The step ends the drive then without counting it as a failure.
        if (!WantsMeal(uid))
            return true;

        var drinkFirst = ChooseDrink(uid);
        if (FindMealSource(uid, needs, social, drinkFirst))
            return true;

        return WantsSource(uid, !drinkFirst) && FindMealSource(uid, needs, social, !drinkFirst);
    }

    private bool FindMealSource(EntityUid uid, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, bool drink)
    {
        needs.WantDrink = drink;
        needs.Machine = null;
        needs.OrderMonitor = null;
        var needed = drink ? WantsDrink(uid) : WantsFood(uid);
        if (needed && _inventory.TryFind(uid, item => SuitsMeal(uid, item, needs, social), out var carried))
        {
            TakeMeal(needs, carried);
            return true;
        }

        if (_orders.TryFindMonitor(uid, drink, out var monitor))
        {
            needs.OrderMonitor = monitor;
            _visitors.SetMoveTarget(uid, _orders.Front(monitor));
            return true;
        }

        if (!needed || _orders.HasOpen(uid))
            return false;

        // Where orders are taken, food on a counter belongs to somebody. Without a monitor it is there for everyone.
        if (!_orders.HasMonitor(uid) && _beacons.FindTrip(uid, drink ? StationVisitorBeaconPurpose.Bar : StationVisitorBeaconPurpose.Cafeteria))
            return true;

        if (!TryPickVend(uid, needs, social, Transform(uid), out var machine))
            return false;

        needs.Machine = machine;
        needs.Vended = false;
        _visitors.SetMoveTarget(uid, machine);
        return true;
    }

    /// <summary>
    /// Eats, orders at a monitor, picks up food in sight, buys it, or waits to be served. A source that gave nothing is dropped and the next one is tried.
    /// </summary>
    public VisitorStep MealStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return VisitorStep.Failed;

        if (needs.BoughtItem is { } item)
            return ContinueMeal(uid, needs, item);

        if (needs.OrderMonitor is { } monitor)
        {
            needs.OrderMonitor = null;
            if (!_orders.TryPlace(uid, monitor, needs.WantDrink))
                NoteFailed(uid, monitor);
            return VisitorStep.Done;
        }

        if (needs.MealItem == null && !WantsMeal(uid))
            return VisitorStep.Done;

        if (needs.MealItem is { } seen)
        {
            needs.MealItem = null;
            if (Exists(seen) && _transform.InRange(uid, seen, PickupReach) && _inventory.TryPickupLoose(uid, seen))
            {
                TakeMeal(needs, seen);
                _beacons.ClearTrip(uid, false);
                return VisitorStep.Running;
            }

            NoteFailed(uid, seen);
            return VisitorStep.Done;
        }

        if (needs.Machine is { } machine)
        {
            var step = Vend(uid, needs, machine, vend => TryChooseItem(machine, vend, needs, social, out var id) ? id : null, out var bought);
            if (step == VisitorStep.Failed)
                FailMachine(uid, needs, machine, TimeSpan.FromSeconds(45));
            else if (bought != null)
                needs.MealItem = bought;
            return step == VisitorStep.Running ? VisitorStep.Running : VisitorStep.Done;
        }

        if (TryFindFood(uid, needs, social, out var food))
        {
            needs.MealItem = food;
            return VisitorStep.Done;
        }

        if (_beacons.TripStep(uid) == VisitorStep.Running)
            return VisitorStep.Running;

        _beacons.ClearTrip(uid, true);
        return VisitorStep.Done;
    }

    private bool TryFindFood(EntityUid uid, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, out EntityUid food)
    {
        food = default;
        var best = float.MaxValue;
        var xform = Transform(uid);
        foreach (var candidate in _lookup.GetEntitiesInRange<EdibleComponent>(xform.Coordinates, FoodSight, LookupFlags.Uncontained))
        {
            var item = candidate.Owner;
            if (!IsLoose(item) || IsFailed(needs, item) || !SuitsMeal(uid, item, needs, social))
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, Transform(item).Coordinates, out var distance) || distance >= best)
                continue;

            if (!_examine.InRangeUnOccluded(uid, item, FoodSight))
                continue;

            best = distance;
            food = item;
        }

        return food.IsValid();
    }

    private bool SuitsMeal(EntityUid uid, EntityUid item, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        return !needs.RefusedItems.Contains(item) && MatchesNeed(uid, item, needs.WantDrink, !needs.WantDrink, social);
    }

    private static void TakeMeal(StationVisitorNeedsComponent needs, EntityUid item)
    {
        needs.BoughtItem = item;
        needs.MealVolume = -1f;
    }

    /// <summary>
    /// Buys one item. Done means the item lies near the machine, Failed means the machine is of no use now.
    /// </summary>
    private VisitorStep Vend(EntityUid uid, StationVisitorNeedsComponent needs, EntityUid machine, Func<VendingMachineComponent, string?> choose, out EntityUid? bought)
    {
        bought = null;
        if (needs.Vended)
        {
            if (needs.WantedItem != null && TryFindLoose(machine, needs.WantedItem, out var loose))
            {
                bought = loose;
                return VisitorStep.Done;
            }

            return _timing.CurTime > needs.WaitUntil ? VisitorStep.Failed : VisitorStep.Running;
        }

        if (!TryComp<VendingMachineComponent>(machine, out var vend)
            || !_transform.InRange(uid, machine, VendorReach)
            || vend.Broken
            || !_power.IsPowered(machine)
            || !_access.IsAllowed(uid, machine))
            return VisitorStep.Failed;

        if (vend.Ejecting || vend.Denying)
            return VisitorStep.Running;

        if (choose(vend) is not { } itemId)
            return VisitorStep.Failed;

        needs.WantedItem = itemId;
        needs.Vended = true;
        needs.WaitUntil = _timing.CurTime + vend.EjectDelay + TimeSpan.FromSeconds(8);
        _vending.AuthorizedVend(machine, uid, InventoryType.Regular, itemId, vend);
        Log.Info($"visitor {ToPrettyString(uid)} bought {itemId} from {ToPrettyString(machine)} credits={needs.Credits}");
        return VisitorStep.Running;
    }

    public bool WantsRest(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        // A customer looks for its seat near the bar or the cafeteria.
        if (_orders.HasOpen(uid))
            return false;

        return needs.Chair != null || IsTired(uid, needs, social);
    }

    public bool FindRest(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryFindChair(uid, needs, Transform(uid), out var chair))
            return false;

        needs.Chair = chair;
        needs.RestUntil = TimeSpan.Zero;
        _visitors.SetMoveTarget(uid, chair);
        return true;
    }

    public VisitorStep RestStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || needs.Chair is not { } chair)
            return VisitorStep.Failed;

        if (needs.RestUntil == TimeSpan.Zero)
        {
            if (!Exists(chair) || !_buckle.TryBuckle(uid, uid, chair, popup: false))
                return VisitorStep.Failed;

            needs.RestUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(18f, 32f));
            visitor.SitUntil = needs.RestUntil;
            return VisitorStep.Running;
        }

        if (_timing.CurTime < needs.RestUntil && _buckle.IsBuckled(uid))
            return VisitorStep.Running;

        _visitors.StandUp((uid, visitor));
        needs.StandingSince = _timing.CurTime;
        needs.Chair = null;
        needs.RestUntil = TimeSpan.Zero;
        return VisitorStep.Done;
    }

    /// <summary>
    /// Forgets the current trip of this system. A failed trip also marks its target, so the next one goes elsewhere.
    /// </summary>
    public void AbandonTrip(EntityUid uid, bool failed)
    {
        _beacons.ClearTrip(uid, failed);
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return;

        if (failed)
        {
            foreach (var target in new[] { needs.Machine, needs.MealItem, needs.ClothesItem, needs.Chair })
            {
                if (target is { } entity)
                    NoteFailed(uid, entity);
            }

            // The way to a monitor does not open up in a minute, and the vending machines are still there.
            if (needs.OrderMonitor is { } monitor)
                needs.FailedMachines[monitor] = _timing.CurTime + TimeSpan.FromMinutes(5);
        }

        EndTalk(uid, needs);
        needs.Machine = null;
        needs.OrderMonitor = null;
        needs.WantedItem = null;
        needs.BoughtItem = null;
        needs.MealItem = null;
        needs.MealVolume = -1f;
        needs.Chair = null;
        needs.RestUntil = TimeSpan.Zero;
        needs.Vended = false;
        needs.WaitUntil = TimeSpan.Zero;
        needs.ClothesItem = null;
    }

    public void NoteFailed(EntityUid uid, EntityUid target)
    {
        if (TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            needs.FailedMachines[target] = _timing.CurTime + TimeSpan.FromSeconds(60);
    }

    public bool IsFailed(EntityUid uid, EntityUid target)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && IsFailed(needs, target);
    }

    private bool IsTired(EntityUid uid, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        if (_buckle.IsBuckled(uid))
            return false;

        var wait = social.Character switch
        {
            StationVisitorCharacter.Calm => 40f,
            StationVisitorCharacter.Curious => 110f,
            StationVisitorCharacter.Lively => 95f,
            _ => 70f,
        };
        return needs.StandingSince != TimeSpan.Zero && _timing.CurTime - needs.StandingSince >= TimeSpan.FromSeconds(wait);
    }
}
