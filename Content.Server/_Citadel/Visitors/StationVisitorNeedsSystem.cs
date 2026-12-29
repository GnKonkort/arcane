using Content.Server._Citadel.NPC;
using Content.Server.AlertLevel;
using Content.Server.NPC.HTN;
using Content.Server.Chat.Systems;
using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared._Orion.VendingMachines.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.DoAfter;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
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
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Chooses a visitor's living need: food, drink, rest, or a short talk. HTN walks to the chosen target and sits.
/// Existing ERP arousal rises from what is already nearby.
/// </summary>
public sealed partial class StationVisitorNeedsSystem : EntitySystem
{
    private const string NearbyArousalSource = "visitor-nearby";

    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly ArousalSystem _arousal = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly IngestionSystem _ingest = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedVendingMachineSystem _vending = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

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
                continue;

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
        needs.NextChoice = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.2f, 1.8f));
        needs.StandingSince = _timing.CurTime;
        needs.LastCompany = _timing.CurTime;
        needs.NextArousalCheck = needs.NextChoice;
        EnsureComp<ArousalComponent>(uid);
    }

    public bool IsSeeking(EntityUid uid)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.Seeking;
    }

    public bool IsResting(EntityUid uid)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.Choice == StationVisitorChoice.Rest && needs.Chair != null;
    }

    /// <summary>
    /// Ends a rest that something else cut short. The travel target set by that interrupt stays.
    /// </summary>
    public void InterruptRest(EntityUid uid)
    {
        if (!IsResting(uid) || !TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return;

        needs.Seeking = false;
        needs.Choice = StationVisitorChoice.None;
        needs.Chair = null;
        needs.RestUntil = TimeSpan.Zero;
        needs.StandingSince = _timing.CurTime;
    }

    public bool HearsAlert(EntityUid uid)
    {
        return TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.AlertUntil > _timing.CurTime;
    }

    public void AbandonTrip(EntityUid uid)
    {
        if (TryComp<StationVisitorComponent>(uid, out var visitor) && TryComp<StationVisitorSocialComponent>(uid, out var social))
            ClearTrip(uid, visitor, social);
    }

    private bool ChooseFood(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform)
    {
        needs.WantDrink = ChooseDrink(uid);
        needs.Choice = needs.WantDrink ? StationVisitorChoice.Drink : StationVisitorChoice.Food;
        if (TryEatCarried(uid, visitor, needs, social))
            return true;

        if (_timing.CurTime < needs.NextSearch)
        {
            needs.Seeking = needs.Machine != null;
            return needs.Seeking;
        }

        needs.NextSearch = _timing.CurTime + TimeSpan.FromSeconds(8);
        if (!TryPickVend(uid, needs, social, xform, out var chosen, out var itemId, out var usable))
        {
            needs.Choice = StationVisitorChoice.None;
            return false;
        }

        StartTrip(uid, visitor, needs, social, chosen, itemId, usable);
        return true;
    }

    private bool CanStartMeal(EntityUid uid, StationVisitorNeedsComponent needs)
    {
        if (_timing.CurTime < needs.NextMeal)
            return false;

        var mouth = new IngestionAttemptEvent(IngestionSystem.DefaultFlags);
        RaiseLocalEvent(uid, ref mouth);
        return !mouth.Cancelled;
    }

    private bool ContinueMeal(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, EntityUid item)
    {
        needs.Seeking = true;
        visitor.TravelTarget = null;
        if (!TryComp<EdibleComponent>(item, out var edible) || !_inventory.TryBringToHand(uid, item))
            return RefuseMeal(uid, visitor, needs, social, item);

        if (TryComp<DoAfterComponent>(uid, out var eating) && eating.DoAfters.Count > 0)
            return true;

        var volume = _ingest.EdibleVolume((item, edible)).Float();
        if (needs.MealVolume >= 0f && volume >= needs.MealVolume)
            return RefuseMeal(uid, visitor, needs, social, item);

        if (TryComp<OpenableComponent>(item, out var openable) && !openable.Opened && openable.OpenableByHand)
            _openable.TryOpen(item, openable, uid);

        if (_ingest.TryIngest(uid, item))
        {
            needs.MealVolume = volume;
            Log.Info($"visitor {ToPrettyString(uid)} eating {ToPrettyString(item)}");
            return true;
        }

        return RefuseMeal(uid, visitor, needs, social, item);
    }

    private bool RefuseMeal(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, EntityUid item)
    {
        var empty = TryComp<EdibleComponent>(item, out var edible) && _ingest.IsEmpty((item, edible));
        needs.RefusedItems.Add(item);
        if (_inventory.IsHolding(uid, item))
            _inventory.TryStow(uid, item);

        EndMeal(uid, visitor, needs, social);
        if (!empty)
        {
            needs.NextMeal = _timing.CurTime + TimeSpan.FromSeconds(30);
            Log.Info($"visitor {ToPrettyString(uid)} refused {ToPrettyString(item)}");
        }

        return false;
    }

    private void EndMeal(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        ClearTrip(uid, visitor, social);
        needs.LastCompany = _timing.CurTime;
    }

    private bool TryEatCarried(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        var wantDrink = ChooseDrink(uid);
        var wantFood = WantsFood(uid);
        if (!wantDrink && !wantFood)
            return false;

        if (!_inventory.TryFind(uid, item => !needs.RefusedItems.Contains(item) && MatchesNeed(uid, item, wantDrink, wantFood, social), out var item))
            return false;

        needs.Seeking = true;
        needs.Choice = wantDrink ? StationVisitorChoice.Drink : StationVisitorChoice.Food;
        needs.BoughtItem = item;
        needs.MealVolume = -1f;
        visitor.TravelTarget = null;
        _visitors.SyncVisitor(uid);
        return ContinueMeal(uid, visitor, needs, social, item);
    }

    private bool ContinueTrip(
        EntityUid uid,
        StationVisitorComponent visitor,
        StationVisitorNeedsComponent needs,
        StationVisitorSocialComponent social,
        EntityUid machine)
    {
        needs.Seeking = true;
        if (needs.WantedItem != null && TryFindLoose(machine, needs.WantedItem, out var loose))
        {
            if (_inventory.TryPickupLoose(uid, loose))
            {
                needs.BoughtItem = loose;
                needs.MealVolume = -1f;
                visitor.TravelTarget = null;
                _visitors.SyncVisitor(uid);
                return ContinueMeal(uid, visitor, needs, social, loose);
            }

            if (_timing.CurTime > needs.WaitUntil)
            {
                FailMachine(uid, visitor, needs, social, machine, "empty");
                return false;
            }

            visitor.TravelTarget = Transform(loose).Coordinates;
            WriteNeedTarget(uid, visitor.TravelTarget.Value);
            _visitors.SyncVisitor(uid);
            return true;
        }

        if (needs.Vended)
        {
            if (_timing.CurTime > needs.WaitUntil)
            {
                FailMachine(uid, visitor, needs, social, machine, "empty");
                return false;
            }

            visitor.TravelTarget = null;
            _visitors.SyncVisitor(uid);
            return true;
        }

        if (!_transform.InRange(uid, machine, 2.8f))
        {
            KeepTravel(uid, visitor, Transform(machine).Coordinates);
            WriteNeedTarget(uid, Transform(machine).Coordinates);
            _visitors.SyncVisitor(uid);
            return true;
        }

        visitor.TravelTarget = null;
        ClearNeedTarget(uid);
        if (!TryComp<VendingMachineComponent>(machine, out var vend))
        {
            FailMachine(uid, visitor, needs, social, machine, "off");
            return false;
        }

        if (!_power.IsPowered(machine) || vend.Broken)
        {
            FailMachine(uid, visitor, needs, social, machine, "off");
            return false;
        }

        if (!_access.IsAllowed(uid, machine))
        {
            FailMachine(uid, visitor, needs, social, machine, "denied");
            return false;
        }

        if (vend.Ejecting || vend.Denying)
        {
            _visitors.SyncVisitor(uid);
            return true;
        }

        if (!TryChooseItem(uid, machine, vend, needs, social, out var itemId, out var type))
        {
            FailMachine(uid, visitor, needs, social, machine, "empty");
            return false;
        }

        needs.WantedItem = itemId;
        needs.Vended = true;
        needs.WaitUntil = _timing.CurTime + vend.EjectDelay + TimeSpan.FromSeconds(8);
        _vending.AuthorizedVend(machine, uid, type, itemId, vend);
        Log.Info($"visitor {ToPrettyString(uid)} bought {itemId} from {ToPrettyString(machine)} credits={needs.Credits}");
        _visitors.SyncVisitor(uid);
        return true;
    }

    private void StartTrip(
        EntityUid uid,
        StationVisitorComponent visitor,
        StationVisitorNeedsComponent needs,
        StationVisitorSocialComponent social,
        EntityUid machine,
        string itemId,
        bool usable)
    {
        StandVisitor(uid, visitor);
        needs.Seeking = true;
        needs.Machine = machine;
        needs.WantedItem = usable ? itemId : null;
        needs.BoughtItem = null;
        needs.Vended = false;
        needs.WaitUntil = _timing.CurTime + TimeSpan.FromSeconds(40);
        visitor.TravelTarget = Transform(machine).Coordinates;
        WriteNeedTarget(uid, visitor.TravelTarget.Value);
        Log.Info($"visitor {ToPrettyString(uid)} walking to vendor {ToPrettyString(machine)} usable={usable}");
        _ = social;
        _visitors.SyncVisitor(uid);
    }

    private bool TryPickVend(
        EntityUid uid,
        StationVisitorNeedsComponent needs,
        StationVisitorSocialComponent social,
        TransformComponent xform,
        out EntityUid machine,
        out string itemId,
        out bool usable)
    {
        machine = default;
        itemId = string.Empty;
        usable = false;
        var station = _stations.GetOwningStation(uid, xform);
        var bestUsable = float.MaxValue;
        var bestFailed = float.MaxValue;
        EntityUid failedMachine = default;
        var foundFailed = false;
        var query = EntityQueryEnumerator<VendingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var vendUid, out var vend, out var vendXform))
        {
            if (vendXform.MapID != xform.MapID || IsFailed(needs, vendUid))
                continue;

            if (station != null && _stations.GetOwningStation(vendUid, vendXform) != station)
                continue;

            if (!HasWantedStock(vendUid, vend, needs, social))
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, vendXform.Coordinates, out var dist))
                continue;

            var open = !vend.Broken && _power.IsPowered(vendUid) && _access.IsAllowed(uid, vendUid);
            if (open && TryChooseItem(uid, vendUid, vend, needs, social, out var chosen, out _) && dist < bestUsable)
            {
                bestUsable = dist;
                machine = vendUid;
                itemId = chosen;
                usable = true;
                continue;
            }

            if (!usable && dist < bestFailed)
            {
                bestFailed = dist;
                failedMachine = vendUid;
                foundFailed = true;
            }
        }

        if (usable)
            return true;

        if (!foundFailed)
            return false;

        machine = failedMachine;
        return true;
    }

    private bool HasWantedStock(EntityUid machine, VendingMachineComponent vend, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        foreach (var entry in _vending.GetAllInventory(machine, vend))
        {
            if (entry.Type != InventoryType.Regular)
                continue;

            if (MatchesPrototype(entry.ID, needs.WantDrink, !needs.WantDrink && true, social))
                return true;
        }

        return false;
    }

    private bool TryChooseItem(
        EntityUid uid,
        EntityUid machine,
        VendingMachineComponent vend,
        StationVisitorNeedsComponent needs,
        StationVisitorSocialComponent social,
        out string itemId,
        out InventoryType type)
    {
        itemId = string.Empty;
        type = InventoryType.Regular;
        var choices = new List<(string Id, InventoryType Type, int Price)>();
        foreach (var entry in _vending.GetAvailableInventory(machine, vend))
        {
            if (entry.Type != InventoryType.Regular || entry.Amount <= 0)
                continue;

            if (!MatchesPrototype(entry.ID, needs.WantDrink, !needs.WantDrink && WantsFood(uid), social))
                continue;

            var price = entry.Price;
            if (TryComp<VendingMachinePricingComponent>(machine, out var pricing) && pricing.AllProductsFree)
                price = 0;

            choices.Add((entry.ID, entry.Type, price));
        }

        if (choices.Count == 0)
            return false;

        choices.Sort((left, right) => left.Price.CompareTo(right.Price));
        var pick = choices[_random.Next(Math.Min(3, choices.Count))];
        itemId = pick.Id;
        type = pick.Type;
        return true;
    }

    private void FailMachine(
        EntityUid uid,
        StationVisitorComponent visitor,
        StationVisitorNeedsComponent needs,
        StationVisitorSocialComponent social,
        EntityUid machine,
        string reason)
    {
        needs.FailedMachines[machine] = _timing.CurTime + TimeSpan.FromSeconds(45);
        Log.Info($"visitor {ToPrettyString(uid)} left vendor {ToPrettyString(machine)} after {reason}");
        ClearTrip(uid, visitor, social);
        needs.NextSearch = _timing.CurTime + TimeSpan.FromSeconds(4);
        needs.NextChoice = _timing.CurTime + TimeSpan.FromSeconds(2);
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

    private bool ChooseRest(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform)
    {
        needs.Choice = StationVisitorChoice.Rest;
        if (_timing.CurTime < needs.NextRestTry)
            return false;

        if (!TryFindChair(uid, xform, out var chair))
        {
            needs.NextRestTry = _timing.CurTime + TimeSpan.FromSeconds(20);
            needs.Choice = StationVisitorChoice.None;
            return false;
        }

        needs.Chair = chair;
        needs.RestUntil = TimeSpan.Zero;
        needs.Seeking = true;
        StandVisitor(uid, visitor);
        visitor.TravelTarget = Transform(chair).Coordinates;
        WriteChair(uid, chair);
        _ = social;
        _visitors.SyncVisitor(uid);
        return true;
    }

    private void StartRestClock(StationVisitorComponent visitor, StationVisitorNeedsComponent needs)
    {
        needs.RestUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(18f, 32f));
        visitor.SitUntil = needs.RestUntil;
    }

    private bool TryFindChair(EntityUid uid, TransformComponent xform, out EntityUid chair)
    {
        chair = default;
        var best = float.MaxValue;
        var found = false;
        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(xform.Coordinates, 8f))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<VehicleComponent>(strap))
                continue;

            if (TryComp<StationVisitorNeedsComponent>(uid, out var needs) && IsFailed(needs, strap.Owner))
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

    private bool ChooseTalk(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!TryFindPartner(uid, social, xform, out var partner))
            return false;

        if (!TryComp<StationVisitorNeedsComponent>(partner, out var partnerNeeds) || !TryComp<StationVisitorSocialComponent>(partner, out var partnerSocial))
            return false;

        needs.Choice = StationVisitorChoice.Social;
        partnerNeeds.Choice = StationVisitorChoice.Social;
        needs.TalkPartner = partner;
        partnerNeeds.TalkPartner = uid;
        needs.TalkLead = true;
        partnerNeeds.TalkLead = false;
        needs.Seeking = true;
        partnerNeeds.Seeking = true;
        needs.TalkUntil = TimeSpan.Zero;
        partnerNeeds.TalkUntil = TimeSpan.Zero;
        needs.WaitUntil = TimeSpan.Zero;
        partnerNeeds.WaitUntil = TimeSpan.Zero;
        StandVisitor(uid, visitor);
        if (TryComp<StationVisitorComponent>(partner, out var partnerVisitor))
        {
            StandVisitor(partner, partnerVisitor);
            partnerVisitor.TravelTarget = Transform(uid).Coordinates;
            _visitors.SyncVisitor(partner);
        }

        visitor.TravelTarget = Transform(partner).Coordinates;
        _ = partnerSocial;
        _visitors.SyncVisitor(uid);
        return true;
    }

    private bool ContinueTalk(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (needs.TalkPartner is not { } partner || !Exists(partner) || !_mobState.IsAlive(partner))
        {
            ClearTrip(uid, visitor, social);
            return false;
        }

        if (IsHeld(uid) || IsHeld(partner) || IsBusy(partner))
        {
            ClearTrip(uid, visitor, social);
            if (TryComp<StationVisitorNeedsComponent>(partner, out var otherNeeds) && TryComp<StationVisitorComponent>(partner, out var otherVisitor) && TryComp<StationVisitorSocialComponent>(partner, out var otherSocial))
                ClearTrip(partner, otherVisitor, otherSocial);
            return false;
        }

        needs.Seeking = true;
        if (!_transform.InRange(uid, partner, 1.8f))
        {
            KeepTravel(uid, visitor, Transform(partner).Coordinates);
            _visitors.SyncVisitor(uid);
            return true;
        }

        visitor.TravelTarget = null;
        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(partner));
        if (needs.TalkUntil == TimeSpan.Zero && needs.TalkLead)
        {
            needs.TalkUntil = _timing.CurTime + TimeSpan.FromSeconds(6);
            var chat = "station-visitor-mind-chat-" + _random.Next(1, 4);
            Speak(uid, chat);
            Log.Info($"visitor {ToPrettyString(uid)} said {chat} to {ToPrettyString(partner)}");
            if (TryComp<StationVisitorNeedsComponent>(partner, out var partnerNeeds))
                partnerNeeds.TalkUntil = needs.TalkUntil;
        }
        else if (needs.TalkUntil == TimeSpan.Zero)
        {
            return true;
        }
        else if (!needs.TalkLead && needs.TalkUntil > _timing.CurTime && needs.WaitUntil == TimeSpan.Zero)
        {
            needs.WaitUntil = _timing.CurTime + TimeSpan.FromSeconds(1.2);
        }
        else if (!needs.TalkLead && needs.WaitUntil != TimeSpan.Zero && _timing.CurTime >= needs.WaitUntil && needs.WaitUntil < needs.TalkUntil)
        {
            var reply = "station-visitor-mind-chat-reply-" + _random.Next(1, 4);
            Speak(uid, reply);
            Log.Info($"visitor {ToPrettyString(uid)} replied {reply}");
            needs.WaitUntil = needs.TalkUntil;
        }

        if (_timing.CurTime < needs.TalkUntil)
        {
            _visitors.SyncVisitor(uid);
            return true;
        }

        needs.LastCompany = _timing.CurTime;
        ClearTrip(uid, visitor, social);
        return false;
    }

    private bool TryFindPartner(EntityUid uid, StationVisitorSocialComponent social, TransformComponent xform, out EntityUid partner)
    {
        partner = default;
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorComponent>(xform.Coordinates, 6f))
        {
            if (other.Owner == uid || other.Comp.Leaving || other.Comp.FollowTarget != null)
                continue;

            if (!TryComp<StationVisitorSocialComponent>(other, out var otherSocial) || otherSocial.Busy || otherSocial.Hostile || IsHeld(other))
                continue;

            if (!TryComp<StationVisitorNeedsComponent>(other, out var otherNeeds) || otherNeeds.Seeking)
                continue;

            if (!_mobState.IsAlive(other) || !_examine.InRangeUnOccluded(uid, other.Owner, 6f))
                continue;

            partner = other.Owner;
            _ = social;
            return true;
        }

        return false;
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
            if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Horny))
                rate *= 2f;
            else if (social.Character == StationVisitorCharacter.Shy)
                rate *= 0.6f;
        }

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
            if (!IsHeld(uid) && _random.Prob(0.35f))
                Speak(uid, "station-visitor-mind-alert");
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
        if (!TryComp<EdibleComponent>(item, out var edible))
            return false;

        if (edible.UtensilRequired || _ingest.IsEmpty((item, edible)))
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

    private bool MatchesPrototype(string prototype, bool wantDrink, bool wantFood, StationVisitorSocialComponent social)
    {
        if (!_proto.TryIndex<EntityPrototype>(prototype, out var proto))
            return false;

        if (!proto.Components.ContainsKey("Edible") || !proto.TryComp(out EdibleComponent? edible, _factory))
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
        var drink = WantsDrink(uid);
        var food = WantsFood(uid);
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

    private bool WantsFood(EntityUid uid)
    {
        if (!TryComp<HungerComponent>(uid, out var hunger))
            return false;

        var threshold = _hunger.GetHungerThreshold(hunger);
        return threshold is HungerThreshold.Peckish or HungerThreshold.Starving or HungerThreshold.Dead;
    }

    private bool WantsDrink(EntityUid uid)
    {
        if (!TryComp<ThirstComponent>(uid, out var thirst))
            return false;

        return thirst.CurrentThirstThreshold is ThirstThreshold.Thirsty or ThirstThreshold.Parched or ThirstThreshold.Dead;
    }

    private bool WantsRest(EntityUid uid, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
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

    private bool WantsCompany(StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        var wait = social.Character switch
        {
            StationVisitorCharacter.Lively or StationVisitorCharacter.Cheerful => 35f,
            StationVisitorCharacter.Shy => 90f,
            _ => 55f,
        };
        return needs.LastCompany != TimeSpan.Zero && _timing.CurTime - needs.LastCompany >= TimeSpan.FromSeconds(wait);
    }

    private void StandVisitor(EntityUid uid, StationVisitorComponent visitor)
    {
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            _buckle.TryUnbuckle(uid, uid, popup: false);

        visitor.SitUntil = TimeSpan.Zero;
    }

    /// <summary>
    /// Keeps a route-chosen approach tile. Resetting it to the blocked goal every tick cancels the path.
    /// </summary>
    private void WriteChair(EntityUid uid, EntityUid chair)
    {
        if (!TryComp<HTNComponent>(uid, out var htn))
            return;

        htn.Blackboard.SetValue("VisitorChair", chair);
        htn.Blackboard.SetValue("VisitorChairTarget", Transform(chair).Coordinates);
    }

    private void WriteNeedTarget(EntityUid uid, EntityCoordinates target)
    {
        _visitors.SetMoveTarget(uid, target);
    }

    private void ClearChair(EntityUid uid)
    {
        if (!TryComp<HTNComponent>(uid, out var htn))
            return;

        htn.Blackboard.Remove<EntityUid>("VisitorChair");
        htn.Blackboard.Remove<EntityCoordinates>("VisitorChairTarget");
    }

    private void ClearNeedTarget(EntityUid uid)
    {
        if (TryComp<HTNComponent>(uid, out var htn))
            htn.Blackboard.Remove<EntityCoordinates>("VisitorNeedTarget");
    }

    private void KeepTravel(EntityUid uid, StationVisitorComponent visitor, EntityCoordinates goal)
    {
        if (visitor.TravelTarget is { } current
            && current.TryDistance(EntityManager, goal, out var away)
            && away <= 6f
            && !_transform.InRange(Transform(uid).Coordinates, current, 1.35f))
            return;

        if (visitor.TravelTarget is not { } held || !held.Equals(goal))
            visitor.TravelTarget = goal;
    }

    private void Speak(EntityUid uid, string key)
    {
        _chat.TrySendInGameICMessage(uid, Loc.GetString(key), InGameICChatType.Speak, false, checkRadioPrefix: false, ignoreActionBlocker: true);
    }

    private bool IsHeld(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        return social.TalkUser != null
            || social.ErpPartner != null
            || social.WatchTarget != null
            || social.Topic == "Sex";
    }

    private bool IsBusy(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) && (social.Busy || social.Hostile);
    }

    private void ClearTrip(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return;

        var partner = needs.TalkPartner;
        needs.Seeking = false;
        needs.Choice = StationVisitorChoice.None;
        needs.Machine = null;
        needs.WantedItem = null;
        needs.BoughtItem = null;
        needs.MealVolume = -1f;
        needs.Chair = null;
        needs.RestUntil = TimeSpan.Zero;
        needs.TalkPartner = null;
        needs.TalkLead = false;
        needs.Vended = false;
        needs.WaitUntil = TimeSpan.Zero;
        needs.TalkUntil = TimeSpan.Zero;
        needs.ClothesItem = null;
        needs.ClothesTripUntil = TimeSpan.Zero;
        ClearChair(uid);
        ClearNeedTarget(uid);
        if (visitor.TravelTarget != null && !visitor.Leaving && social.SexPhase == StationVisitorSexPhase.None)
            visitor.TravelTarget = null;

        if (partner is { } other && TryComp<StationVisitorNeedsComponent>(other, out var otherNeeds) && otherNeeds.TalkPartner == uid)
        {
            otherNeeds.TalkPartner = null;
            otherNeeds.Seeking = false;
            otherNeeds.Choice = StationVisitorChoice.None;
            otherNeeds.TalkUntil = TimeSpan.Zero;
            otherNeeds.LastCompany = _timing.CurTime;
            if (TryComp<StationVisitorComponent>(other, out var otherVisitor) && otherVisitor.TravelTarget != null && !otherVisitor.Leaving
                && !(TryComp<StationVisitorSocialComponent>(other, out var otherSocial) && otherSocial.SexPhase != StationVisitorSexPhase.None))
                otherVisitor.TravelTarget = null;
        }

        needs.LastCompany = needs.LastCompany == TimeSpan.Zero ? _timing.CurTime : needs.LastCompany;
        _ = social;
    }
}
