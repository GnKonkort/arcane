using Content.Server._Citadel.NPC;
using Content.Server.Nutrition.Components;
using Content.Server.AlertLevel;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared._Orion.VendingMachines.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
using Content.Shared.Fluids.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.Components;
using Content.Shared.Storage;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Station;
using Content.Shared.VendingMachines;
using Content.Goobstation.Shared.Vehicles;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Living needs of a visitor: food, drink, rest, clothes, and a short talk. The drive system decides when each one runs.
/// Existing ERP arousal rises from what is already nearby.
/// </summary>
public sealed partial class StationVisitorNeedsSystem : EntitySystem
{
    private const string NearbyArousalSource = "visitor-nearby";
    private const float NearbyArousalLimit = 60f;

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly ArousalSystem _arousal = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly IngestionSystem _ingest = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly StationVisitorPantrySystem _pantry = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedVendingMachineSystem _vending = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<AlertLevelChangedEvent>(OnAlert);
        SubscribeLocalEvent<ErpInteractionWitnessEvent>(OnErpWitness);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<StationVisitorNeedsComponent, StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var needs, out var visitor, out var xform))
        {
            if (!_mobState.IsAlive(uid) || visitor.Leaving)
            {
                // Nobody counts the limit any more, so nothing may go on adding up.
                if (TryComp<ArousalComponent>(uid, out var lust) && lust.PassiveSources.ContainsKey(NearbyArousalSource))
                    _arousal.RemovePassiveSource(uid, NearbyArousalSource, lust);
                continue;
            }

            if (_timing.CurTime >= needs.NextArousalCheck)
            {
                needs.NextArousalCheck = _timing.CurTime + TimeSpan.FromSeconds(1);
                UpdateArousal(uid, needs, xform);
            }

            if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
                needs.StandingSince = _timing.CurTime;
            else if (needs.StandingSince == TimeSpan.Zero)
                needs.StandingSince = _timing.CurTime;
        }
    }

    public void InitializeVisitor(EntityUid uid)
    {
        var needs = EnsureComp<StationVisitorNeedsComponent>(uid);
        needs.Credits = _random.Next(70, 141);
        needs.StandingSince = _timing.CurTime;
        needs.LastCompany = _timing.CurTime;
        needs.NextArousalCheck = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.2f, 1.8f));
        EnsureComp<ArousalComponent>(uid);
    }

    public bool HearsAlert(EntityUid uid)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.AlertUntil > _timing.CurTime;
    }

    private bool CanStartMeal(EntityUid uid, StationVisitorNeedsComponent needs)
    {
        if (_timing.CurTime < needs.NextMeal)
            return false;

        var mouth = new IngestionAttemptEvent(IngestionSystem.DefaultFlags);
        RaiseLocalEvent(uid, ref mouth);
        return !mouth.Cancelled;
    }

    private VisitorStep ContinueMeal(EntityUid uid, StationVisitorNeedsComponent needs, EntityUid item)
    {
        if (!TryComp<EdibleComponent>(item, out var edible)
            || HasComp<BadFoodComponent>(item)
            || !_inventory.TryBringToHand(uid, item))
            return RefuseMeal(uid, needs, item);

        if (TryComp<DoAfterComponent>(uid, out var eating) && eating.DoAfters.Count > 0)
            return VisitorStep.Running;

        var volume = _ingest.EdibleVolume((item, edible)).Float();
        if (needs.MealVolume >= 0f && volume >= needs.MealVolume)
            return RefuseMeal(uid, needs, item);

        if (TryComp<OpenableComponent>(item, out var openable) && !openable.Opened && openable.OpenableByHand)
            _openable.TryOpen(item, openable, uid);

        if (!_ingest.TryIngest(uid, item))
            return RefuseMeal(uid, needs, item);

        needs.MealVolume = volume;
        Log.Info($"visitor {ToPrettyString(uid)} eating {ToPrettyString(item)}");
        return VisitorStep.Running;
    }

    /// <summary>
    /// Puts away an empty or unwanted item. After an unwanted one the next meal waits, so this always ends the current plan.
    /// </summary>
    private VisitorStep RefuseMeal(EntityUid uid, StationVisitorNeedsComponent needs, EntityUid item)
    {
        var empty = TryComp<EdibleComponent>(item, out var edible) && _ingest.IsEmpty((item, edible));
        needs.RefusedItems.Add(item);
        if (!_orders.FinishServed(uid, item, empty) && _inventory.IsHolding(uid, item))
            _inventory.TryStow(uid, item);

        needs.BoughtItem = null;
        needs.MealVolume = -1f;
        if (Exists(item) && !empty)
        {
            needs.NextMeal = _timing.CurTime + TimeSpan.FromSeconds(30);
            Log.Info($"visitor {ToPrettyString(uid)} refused {ToPrettyString(item)}");
        }

        return VisitorStep.Done;
    }

    private bool TryPickVend(EntityUid uid, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform, out EntityUid machine)
    {
        machine = default;
        var station = _stations.GetOwningStation(uid, xform);
        var best = float.MaxValue;
        var query = EntityQueryEnumerator<VendingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var vendUid, out var vend, out var vendXform))
        {
            if (vendXform.MapID != xform.MapID || vend.Broken || IsFailed(needs, vendUid) || !_prison.Allows(uid, vendUid))
                continue;

            if (station != null && _stations.GetOwningStation(vendUid, vendXform) != station)
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, vendXform.Coordinates, out var dist) || dist >= best)
                continue;

            if (!_power.IsPowered(vendUid) || !_access.IsAllowed(uid, vendUid) || !TryChooseItem(vendUid, vend, needs, social, out _))
                continue;

            best = dist;
            machine = vendUid;
        }

        return machine.IsValid();
    }

    private bool TryChooseItem(EntityUid machine, VendingMachineComponent vend, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, out string itemId)
    {
        itemId = string.Empty;
        var choices = new List<(string Id, int Price)>();
        foreach (var entry in _vending.GetAvailableInventory(machine, vend))
        {
            if (entry.Type != InventoryType.Regular || entry.Amount <= 0)
                continue;

            if (!MatchesPrototype(entry.ID, needs.WantDrink, !needs.WantDrink, social))
                continue;

            var price = entry.Price;
            if (TryComp<VendingMachinePricingComponent>(machine, out var pricing) && pricing.AllProductsFree)
                price = 0;

            choices.Add((entry.ID, price));
        }

        if (choices.Count == 0)
            return false;

        choices.Sort((left, right) => left.Price.CompareTo(right.Price));
        itemId = choices[_random.Next(Math.Min(3, choices.Count))].Id;
        return true;
    }

    private void FailMachine(EntityUid uid, StationVisitorNeedsComponent needs, EntityUid machine, TimeSpan pause)
    {
        needs.FailedMachines[machine] = _timing.CurTime + pause;
        needs.Machine = null;
        needs.WantedItem = null;
        needs.Vended = false;
        Log.Info($"visitor {ToPrettyString(uid)} left vendor {ToPrettyString(machine)}");
    }

    private bool IsFailed(StationVisitorNeedsComponent needs, EntityUid machine)
    {
        if (!needs.FailedMachines.TryGetValue(machine, out var until))
            return false;

        if (until > _timing.CurTime)
            return true;

        needs.FailedMachines.Remove(machine);
        return false;
    }

    private bool TryFindChair(EntityUid uid, StationVisitorNeedsComponent needs, TransformComponent xform, out EntityUid chair)
    {
        chair = default;
        var best = float.MaxValue;
        var found = false;
        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(xform.Coordinates, 8f))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<VehicleComponent>(strap) || !_prison.Allows(uid, strap))
                continue;

            if (IsFailed(needs, strap.Owner))
                continue;

            if (!_examine.InRangeUnOccluded(uid, strap.Owner, 8f))
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, Transform(strap).Coordinates, out var dist) || dist >= best)
                continue;

            best = dist;
            chair = strap.Owner;
            found = true;
        }

        return found;
    }

    private void UpdateArousal(EntityUid uid, StationVisitorNeedsComponent needs, TransformComponent xform)
    {
        if (!TryComp<ArousalComponent>(uid, out var arousal) || !_arousal.CanAddArousal(uid, arousal))
        {
            _arousal.RemovePassiveSource(uid, NearbyArousalSource, arousal);
            return;
        }

        var naked = false;
        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(xform.Coordinates, 7f))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other))
                continue;

            if (!_examine.InRangeUnOccluded(uid, other.Owner, 7f))
                continue;

            if (!StationVisitorExposure.IntimateVisible(other.Owner, EntityManager))
                continue;

            naked = true;
            break;
        }

        var erp = needs.ErpSeenUntil > _timing.CurTime;
        if (!naked && !erp)
        {
            _arousal.RemovePassiveSource(uid, NearbyArousalSource, arousal);
            return;
        }

        var rate = erp ? 1.6f : 1.1f;
        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
        {
            if (social.IsHorny)
                rate *= 2f;
            else if (social.Character == StationVisitorCharacter.Shy)
                rate *= 0.6f;
        }

        // What happens around can only warm the visitor up. The rate holds until the next check, so it covers no more than what is left.
        var room = NearbyArousalLimit - _arousal.GetArousal(arousal);
        if (room <= 0f)
        {
            _arousal.RemovePassiveSource(uid, NearbyArousalSource, arousal);
            return;
        }

        rate = Math.Min(rate, room);
        var before = arousal.PassiveSources.ContainsKey(NearbyArousalSource);
        _arousal.SetPassiveSource(uid, NearbyArousalSource, rate, arousal);
        if (!before)
            Log.Info($"visitor {ToPrettyString(uid)} arousal rising rate={rate:0.00} value={_arousal.GetArousal(arousal):0.00} naked={naked} erp={erp}");
    }

    private void OnErpWitness(ErpInteractionWitnessEvent args)
    {
        NoteErp(args.User);
        NoteErp(args.Target);
    }

    private void NoteErp(EntityUid source)
    {
        var xform = Transform(source);
        foreach (var visitor in _lookup.GetEntitiesInRange<StationVisitorNeedsComponent>(xform.Coordinates, 8f))
        {
            if (!_examine.InRangeUnOccluded(visitor.Owner, source, 8f))
                continue;

            visitor.Comp.ErpSeenUntil = _timing.CurTime + TimeSpan.FromSeconds(4);
        }
    }

    private void OnAlert(AlertLevelChangedEvent args)
    {
        if (args.AlertLevel is not ("yellow" or "red" or "gamma" or "delta"))
            return;

        var query = EntityQueryEnumerator<StationVisitorNeedsComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var needs, out var visitor))
        {
            if (visitor.Station != args.Station)
                continue;

            needs.AlertUntil = _timing.CurTime + TimeSpan.FromMinutes(2);
            if (_random.Prob(0.35f))
                _speech.SayLater(uid, args.AlertLevel == "yellow" ? "alert" : "alert-red", _random.NextFloat(1f, 8f), urgent: args.AlertLevel != "yellow");
        }
    }

    private bool TryFindLoose(EntityUid machine, string prototype, out EntityUid item)
    {
        item = default;
        foreach (var loose in _lookup.GetEntitiesInRange<ItemComponent>(Transform(machine).Coordinates, 3.5f))
        {
            if (MetaData(loose).EntityPrototype?.ID != prototype || Transform(loose).ParentUid != Transform(machine).GridUid && Transform(loose).ParentUid != Transform(machine).MapUid)
                continue;

            item = loose;
            return true;
        }

        return false;
    }

    private bool MatchesNeed(EntityUid uid, EntityUid item, bool wantDrink, bool wantFood, StationVisitorSocialComponent social)
    {
        if (!TryComp<EdibleComponent>(item, out var edible) || HasComp<BadFoodComponent>(item))
            return false;

        if (edible.UtensilRequired || _ingest.IsEmpty((item, edible)))
            return false;

        // A spray bottle counts as a drink, but there is a medicine or a cleaner in it.
        if (HasComp<SprayComponent>(item) || IsSeasoning(MetaData(item).EntityPrototype?.ID))
            return false;

        if (TryComp<OpenableComponent>(item, out var openable) && !openable.Opened && !openable.OpenableByHand)
            return false;

        if (TryComp<StorageComponent>(item, out var storage) && storage.Container.ContainedEntities.Count > 0)
            return false;

        if (wantDrink && edible.Edible == IngestionSystem.Drink)
            return AllowsDrink(item, social) && _ingest.CanIngest(uid, item);

        if (wantFood && edible.Edible == IngestionSystem.Food)
            return _ingest.CanIngest(uid, item);

        return false;
    }

    /// <summary>
    /// Something put into the visitor's hands to eat or drink at once.
    /// </summary>
    public bool Serve(EntityUid uid, EntityUid item)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || needs.BoughtItem != null || !_ingest.CanIngest(uid, item))
            return false;

        needs.RefusedItems.Remove(item);
        TakeMeal(needs, item);
        return true;
    }

    /// <summary>
    /// Sauces, salt, and pepper count as drinks as well, and nobody drinks those.
    /// </summary>
    private static bool IsSeasoning(string? prototype)
    {
        return prototype != null
            && (prototype.Contains("Condiment", StringComparison.Ordinal) || prototype.StartsWith("FoodShaker", StringComparison.Ordinal));
    }

    private bool MatchesPrototype(string prototype, bool wantDrink, bool wantFood, StationVisitorSocialComponent social)
    {
        if (IsSeasoning(prototype) || !_proto.TryIndex<EntityPrototype>(prototype, out var proto))
            return false;

        if (!proto.Components.ContainsKey("Edible") || !proto.TryComp(out EdibleComponent? edible, _factory))
            return false;

        // Paper, soap, and other things that can be swallowed but are not food.
        if (proto.Components.ContainsKey("BadFood"))
            return false;

        // Clothing in this build is edible only with special digestion, so a clothing machine is not food.
        if (edible.RequiresSpecialDigestion || edible.UtensilRequired)
            return false;

        if (proto.TryComp(out OpenableComponent? openable, _factory) && !openable.Opened && !openable.OpenableByHand)
            return false;

        var solutionName = proto.TryComp(out Content.Shared.Chemistry.Components.DrainableSolutionComponent? drainable, _factory)
            ? drainable.Solution
            : edible.Solution;
        if (proto.TryComp(out SolutionContainerManagerComponent? solutions, _factory) && solutions.Solutions != null)
        {
            foreach (var (name, contents) in solutions.Solutions)
            {
                if (name == solutionName && contents.Volume <= 0)
                    return false;
            }
        }

        if (wantDrink && edible.Edible == IngestionSystem.Drink)
            return AllowsPrototypeDrink(proto, social);

        return wantFood && edible.Edible == IngestionSystem.Food;
    }

    private bool AllowsDrink(EntityUid item, StationVisitorSocialComponent social)
    {
        if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic))
            return true;

        if (!TryComp<EdibleComponent>(item, out var edible))
            return false;

        if (!_solutions.TryGetSolution(item, edible.Solution, out _, out var solution))
            return true;

        return !SolutionHasAlcohol(solution);
    }

    private bool AllowsPrototypeDrink(EntityPrototype proto, StationVisitorSocialComponent social)
    {
        if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic))
            return true;

        if (!proto.TryComp(out SolutionContainerManagerComponent? solutions, _factory) || solutions.Solutions == null)
            return true;

        foreach (var solution in solutions.Solutions.Values)
        {
            if (SolutionHasAlcohol(solution))
                return false;
        }

        return true;
    }

    private bool SolutionHasAlcohol(Content.Shared.Chemistry.Components.Solution solution)
    {
        foreach (var reagent in solution.Contents)
        {
            if (!_proto.TryIndex(reagent.Reagent.Prototype, out ReagentPrototype? proto))
                continue;

            // Non-alcoholic drinks live in the NonAlcoholicDrinks group, so only the alcoholic group counts.
            if (proto.Group.StartsWith("Alcohol", StringComparison.OrdinalIgnoreCase) || proto.ID.Contains("Ethanol", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private bool ChooseDrink(EntityUid uid)
    {
        var drink = WantsSource(uid, true);
        var food = WantsSource(uid, false);
        if (drink && !food)
            return true;
        if (food && !drink)
            return false;
        if (!drink)
            return false;

        var thirst = TryComp<ThirstComponent>(uid, out var thirstComp) ? thirstComp.CurrentThirst / 450f : 1f;
        var hunger = TryComp<HungerComponent>(uid, out var hungerComp) ? _hunger.GetHunger(hungerComp) / 150f : 1f;
        return thirst <= hunger;
    }

    public bool WantsFood(EntityUid uid)
    {
        if (!TryComp<HungerComponent>(uid, out var hunger))
            return false;

        var threshold = _hunger.GetHungerThreshold(hunger);
        return threshold is HungerThreshold.Peckish or HungerThreshold.Starving or HungerThreshold.Dead;
    }

    public bool WantsDrink(EntityUid uid)
    {
        if (!TryComp<ThirstComponent>(uid, out var thirst))
            return false;

        return thirst.CurrentThirstThreshold is ThirstThreshold.Thirsty or ThirstThreshold.Parched or ThirstThreshold.Dead;
    }

    private bool WantsCompany(StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        var wait = social.Character switch
        {
            StationVisitorCharacter.Lively or StationVisitorCharacter.Cheerful => 60f,
            StationVisitorCharacter.Shy => 140f,
            _ => 90f,
        };
        return needs.LastCompany != TimeSpan.Zero && _timing.CurTime - needs.LastCompany >= TimeSpan.FromSeconds(wait);
    }

    /// <summary>
    /// The visitor sits and has found its rest, so somebody may talk to it.
    /// </summary>
    public bool IsResting(EntityUid uid)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.RestUntil > _timing.CurTime;
    }

    public void NoteCompany(EntityUid uid)
    {
        if (TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            needs.LastCompany = _timing.CurTime;
    }
}
