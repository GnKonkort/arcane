using System.Linq;
using Content.Goobstation.Maths.FixedPoint;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared._DV.Chemistry.Components;
using Content.Shared._EinsteinEngines.Silicon.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Prototypes;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.DoAfter;
using Content.Shared.EntityConditions;
using Content.Shared.EntityConditions.Conditions;
using Content.Shared.EntityConditions.Conditions.Body;
using Content.Shared.EntityEffects;
using Content.Shared.EntityEffects.Effects.Body;
using Content.Shared.EntityEffects.Effects.Damage;
using Content.Shared.Examine;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Medical;
using Content.Shared.Medical.Healing;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Robust.Shared.Containers;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Lets NPCs treat themselves and their allies the way players do: they take a bandage, ointment, pill, or injector into
/// the hand and use it. The item's own system does the healing; this one decides when it is safe and what helps.
/// </summary>
public sealed partial class NpcFirstAidSystem : EntitySystem
{
    /// <summary>
    /// Share of health lost at which the NPC treats itself: with no enemies around, and while one is near but out of sight.
    /// </summary>
    private const float CalmHurt = 0.05f;
    private const float AlertHurt = 0.25f;

    private const float PickupReach = 2f;
    private const float StandingSpeed = 0.2f;

    /// <summary>
    /// A reagent that already works in the blood in this amount is not taken again.
    /// </summary>
    private const float ActiveDose = 3f;

    /// <summary>
    /// Bandages come before anything else while the NPC bleeds.
    /// </summary>
    private const float BleedingWorth = 30f;
    private const float BloodWorth = 10f;
    private const float LowBlood = 0.8f;

    /// <summary>
    /// Something that stops bleeding and heals less than this per use is a bandage, not a cure for wounds.
    /// </summary>
    private const float BandageHealing = 10f;

    /// <summary>
    /// How deep to look for medicine: a pill bottle inside a medkit inside the backpack.
    /// </summary>
    private const int ContainerDepth = 2;

    /// <summary>
    /// These two injectors have a purpose of their own and are never used as ordinary medicine.
    /// </summary>
    private static readonly ProtoId<TagPrototype> EmergencyPen = "EmergencyMedipen";
    private static readonly ProtoId<TagPrototype> SpacePen = "SpaceMedipen";
    private static readonly ProtoId<ReagentPrototype> PressureDrug = "Barozine";

    private static readonly TimeSpan QuickTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(0.3);
    private static readonly TimeSpan InterruptPause = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan SearchPause = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan UselessPause = TimeSpan.FromSeconds(60);

    /// <summary>
    /// A defibrillator needs five seconds between shocks.
    /// </summary>
    private static readonly TimeSpan RechargePause = TimeSpan.FromSeconds(6);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly BarotraumaSystem _barotrauma = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly HealingSystem _healing = default!;
    [Dependency] private readonly IngestionSystem _ingestion = default!;
    [Dependency] private readonly InjectorSystem _injectors = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly NpcBrawlerSystem _brawlers = default!;
    [Dependency] private readonly NpcCombatGunSystem _guns = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly SharedBloodstreamSystem _blood = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedEntityConditionsSystem _conditions = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    /// <summary>
    /// True when the NPC is hurt, carries something that helps, and has a safe moment to use it.
    /// </summary>
    public bool CanTreat(EntityUid npc)
    {
        return TryPlanTreatment(npc, out _, out _);
    }

    public void StartTreatment(EntityUid npc)
    {
        if (TryPlanTreatment(npc, out var item, out var quick))
            BeginUse(npc, npc, item, quick);
    }

    public HTNOperatorStatus UpdateTreatment(EntityUid npc)
    {
        return TryComp<NpcFirstAidComponent>(npc, out var aid) && aid.Treatment is { } treatment
            ? UpdateUse(npc, treatment)
            : HTNOperatorStatus.Failed;
    }

    /// <summary>
    /// Stops an unfinished action and puts the item away.
    /// </summary>
    public void StopTreatment(EntityUid npc)
    {
        if (TryComp<NpcFirstAidComponent>(npc, out var aid))
            FinishUse(npc, aid);
    }

    private bool BeginUse(EntityUid npc, EntityUid patient, EntityUid item, bool quick)
    {
        _brawlers.Sheathe(npc);

        // A gun may stay in the other hand, but not wielded with both.
        var gun = _guns.LowerHeldGun(npc);
        if (HasComp<MultiHandedItemComponent>(item))
        {
            _guns.TryHolsterGuns(npc);
            gun = EntityUid.Invalid;
        }

        if (!_inventory.IsHolding(npc, item))
            _inventory.TryFreeHandsExcept(npc, gun);

        var now = _timing.CurTime;
        var aid = EnsureComp<NpcFirstAidComponent>(npc);
        if (!_inventory.TryBringToHand(npc, item) || !_hands.TrySelect(npc, item))
        {
            aid.NextTreatment = now + InterruptPause;
            return false;
        }

        aid.Treatment = new NpcTreatment
        {
            Item = item,
            Patient = patient,
            Quick = quick,
            ForBleeding = IsBandage(item) && IsBleeding(patient),
            StartBy = now + StopTime,
            Amount = GetAmount(item),
        };
        _debug.LogAction(npc, "treat-begin", item, $"patient={ToPrettyString(patient)} hurt={GetHurt(patient):0.00}");
        return true;
    }

    private HTNOperatorStatus UpdateUse(EntityUid npc, NpcTreatment treatment)
    {
        var now = _timing.CurTime;
        if (!treatment.Applied)
        {
            // Moving breaks the action, and the NPC may still be sliding to a stop.
            if (now < treatment.StartBy && IsMoving(npc))
                return HTNOperatorStatus.Continuing;

            Apply(npc, treatment);
            return treatment.Action != null ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Finished;
        }

        if (treatment.Action is not { Cancelled: false, Completed: false })
            return HTNOperatorStatus.Finished;

        if (treatment.ForBleeding && !IsBleeding(treatment.Patient))
        {
            treatment.Enough = true;
            return HTNOperatorStatus.Finished;
        }

        if (treatment.Quick || now < treatment.NextLook)
            return HTNOperatorStatus.Continuing;

        treatment.NextLook = now + LookInterval;
        return SeesEnemy(npc) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }

    private void FinishUse(EntityUid npc, NpcFirstAidComponent aid)
    {
        if (aid.Treatment is not { } treatment)
            return;

        aid.Treatment = null;
        var now = _timing.CurTime;
        var action = treatment.Action;
        if (action is { Cancelled: false, Completed: false })
            _doAfter.Cancel(action.Id);

        var item = treatment.Item;
        var patient = treatment.Patient;
        var left = GetAmount(item);
        var interrupted = !treatment.Enough && action is { Cancelled: true };
        var shocked = HasComp<DefibrillatorComponent>(item);
        if (interrupted)
        {
            aid.NextTreatment = now + InterruptPause;
        }
        else if (!treatment.Enough && treatment.Applied && left > 0f && left >= treatment.Amount)
        {
            foreach (var old in aid.Useless.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
            {
                aid.Useless.Remove(old);
            }

            aid.Useless[(item, patient)] = now + (shocked ? RechargePause : UselessPause);
        }

        _debug.LogAction(npc, "treat-end", extra: $"patient={ToPrettyString(patient)} interrupted={interrupted} amount={treatment.Amount}->{left} hurt={GetHurt(patient):0.00}");
        if (IsGone(item))
            return;

        if (shocked)
        {
            _toggle.TryDeactivate(item, npc);
            if (!interrupted && treatment.Applied && !TerminatingOrDeleted(patient))
                EnsureComp<NpcFirstAidComponent>(patient).FailedZaps = _mobState.IsDead(patient) ? Comp<NpcFirstAidComponent>(patient).FailedZaps + 1 : 0;
        }

        if (!_inventory.IsHolding(npc, item))
            return;

        // A big defibrillator would keep both hands busy.
        if (left <= 0f || !_inventory.TryStore(npc, item) && HasComp<MultiHandedItemComponent>(item))
            _inventory.TryPutDown(npc, item);
    }

    /// <summary>
    /// Finds the nearest useful medicine lying around when the NPC, or an ally near it, has nothing that helps.
    /// </summary>
    public bool TryFindLooseMedicine(EntityUid npc, float range, out EntityUid item)
    {
        item = default;
        if (!CanUseHands(npc))
            return false;

        var now = _timing.CurTime;
        var aid = EnsureComp<NpcFirstAidComponent>(npc);
        if (now < aid.NextSearch || SeesEnemy(npc))
            return false;

        if (NeedsTreatment(npc) && !TryChooseItem(npc, npc, AllowedForSelf(npc, Carried(npc)), false, out _, out _) &&
            TryFindLooseFor(npc, npc, range, IsLimitedToBleeding(npc), out item) ||
            TryFindForAlly(npc, range, out item))
        {
            aid.Wanted = item;
            return true;
        }

        aid.NextSearch = now + SearchPause;
        return false;
    }

    public bool TryTakeMedicine(EntityUid npc)
    {
        var aid = EnsureComp<NpcFirstAidComponent>(npc);
        aid.NextSearch = _timing.CurTime + SearchPause;
        if (aid.Wanted is not { } item || IsGone(item) || _containers.IsEntityInContainer(item) || !_transform.InRange(npc, item, PickupReach))
            return false;

        aid.Wanted = null;
        var taken = _inventory.TryStore(npc, item);
        if (!taken)
        {
            if (HasComp<MultiHandedItemComponent>(item))
            {
                _guns.TryHolsterGuns(npc);
                _inventory.TryFreeHandsExcept(npc, EntityUid.Invalid);
            }

            taken = _inventory.TryHold(npc, item);
        }

        if (taken)
            aid.NextPatientSearch = TimeSpan.Zero;
        else
            aid.NextSearch = _timing.CurTime + UselessPause;

        _debug.LogAction(npc, "take-medicine", item, taken ? "ok" : "failed");
        return taken;
    }

    /// <summary>
    /// Finds loose medicine for a patient. Bandages come last unless the patient bleeds.
    /// </summary>
    private bool TryFindLooseFor(EntityUid npc, EntityUid patient, float range, bool onlyBleeding, out EntityUid item)
    {
        var bleeding = IsBleeding(patient);
        item = default;
        if (onlyBleeding && !bleeding)
            return false;

        return TryFindNearest(npc, range, ent => Helps(ent) && (bleeding || !IsBandage(ent)), out item) ||
               !bleeding && TryFindNearest(npc, range, Helps, out item);

        bool Helps(EntityUid ent)
        {
            return (!onlyBleeding || StopsBleeding(ent)) && TryChooseItem(npc, patient, [ent], false, out _, out _);
        }
    }

    private bool TryFindNearest(EntityUid npc, float range, Func<EntityUid, bool> helps, out EntityUid item)
    {
        var origin = _transform.GetMapCoordinates(npc);
        var found = new HashSet<EntityUid>();
        found.UnionWith(_lookup.GetEntitiesInRange<HealingComponent>(origin, range).Select(ent => ent.Owner));
        found.UnionWith(_lookup.GetEntitiesInRange<InjectorComponent>(origin, range).Select(ent => ent.Owner));
        found.UnionWith(_lookup.GetEntitiesInRange<PillComponent>(origin, range).Select(ent => ent.Owner));
        found.UnionWith(_lookup.GetEntitiesInRange<DefibrillatorComponent>(origin, range).Select(ent => ent.Owner));
        return _guns.TryGetNearestReachable(npc, found.Where(helps), range, out item);
    }

    private bool TryPlanTreatment(EntityUid npc, out EntityUid item, out bool quick)
    {
        // Vacuum kills faster than bullets, so this injector does not wait for a safe moment.
        quick = true;
        if (CanUseHands(npc) && LacksPressure(npc) && TryFindPen(npc, npc, SpacePen, PressureDrug, out item))
            return true;

        item = default;
        quick = false;
        if (!NeedsTreatment(npc))
            return false;

        if (!SeesEnemy(npc))
        {
            return TryChooseItem(npc, npc, AllowedForSelf(npc, Carried(npc)), false, out item, out quick);
        }

        // In the open only an injector or a pill is worth the time, and only when the NPC is about to fall.
        var retreatHealth = TryComp<NpcTacticsComponent>(npc, out var tactics) ? tactics.RetreatHealth : 0f;
        return retreatHealth > 0f &&
               GetHurt(npc) >= 1f - retreatHealth &&
               TryChooseItem(npc, npc, Carried(npc), true, out item, out quick);
    }

    /// <summary>
    /// Scratches are not worth an ointment, and wounds are left to a free medic. Bleeding cannot wait in either case.
    /// </summary>
    private bool IsLimitedToBleeding(EntityUid npc)
    {
        return GetHurt(npc) < GetHurtLimit(npc) || !IsAlert(npc) && IsMedicFree(npc, npc);
    }

    private IEnumerable<EntityUid> AllowedForSelf(EntityUid npc, IEnumerable<EntityUid> items)
    {
        if (!IsLimitedToBleeding(npc))
            return items;

        return IsBleeding(npc) ? items.Where(StopsBleeding) : [];
    }

    private bool CanUseHands(EntityUid npc)
    {
        return HasComp<HandsComponent>(npc) &&
               _mobState.IsAlive(npc) &&
               _blocker.CanInteract(npc, npc) &&
               (!TryComp<NpcFirstAidComponent>(npc, out var aid) || _timing.CurTime >= aid.NextTreatment);
    }

    private bool NeedsTreatment(EntityUid npc)
    {
        return CanUseHands(npc) && (GetHurt(npc) >= GetHurtLimit(npc) || IsBleeding(npc));
    }

    private float GetHurtLimit(EntityUid npc)
    {
        return IsAlert(npc) ? AlertHurt : CalmHurt;
    }

    private bool IsAlert(EntityUid npc)
    {
        return TryComp<NpcCombatGunComponent>(npc, out var timers) && _timing.CurTime < timers.AlertUntil;
    }

    private bool IsMoving(EntityUid npc)
    {
        return TryComp<PhysicsComponent>(npc, out var body) && body.LinearVelocity.Length() > StandingSpeed;
    }

    /// <summary>
    /// True in a vacuum or thin air without a suit or another protection from it.
    /// </summary>
    private bool LacksPressure(EntityUid npc)
    {
        return TryComp<BarotraumaComponent>(npc, out var barotrauma) &&
               _barotrauma.GetFeltLowPressure(npc, barotrauma, _atmosphere.GetContainingMixture(npc)?.Pressure ?? 0f) <= Atmospherics.HazardLowPressure;
    }

    /// <summary>
    /// Finds a full injector of one kind, unless its drug already works in the patient's blood.
    /// </summary>
    private bool TryFindPen(EntityUid npc, EntityUid patient, ProtoId<TagPrototype> kind, ProtoId<ReagentPrototype> drug, out EntityUid item)
    {
        item = default;
        if (!TryComp<BloodstreamComponent>(patient, out var blood) ||
            HasComp<BlockInjectionComponent>(patient) ||
            _solutions.TryGetSolution(patient, blood.BloodSolutionName, out _, out var inBlood) &&
            inBlood.GetTotalPrototypeQuantity(drug) > 0)
            return false;

        item = Carried(npc).FirstOrDefault(ent => _tags.HasTag(ent, kind) && HasComp<InjectorComponent>(ent) && GetAmount(ent) > 0f);
        return item.IsValid();
    }

    private bool IsBandage(EntityUid item)
    {
        return TryComp<HealingComponent>(item, out var healing) &&
               healing.BloodlossModifier < 0f &&
               -healing.Damage.GetTotal().Float() < BandageHealing;
    }

    private bool StopsBleeding(EntityUid item)
    {
        return TryComp<HealingComponent>(item, out var healing) ? healing.BloodlossModifier < 0f : HasComp<InjectorComponent>(item);
    }

    private float GetHurt(EntityUid npc)
    {
        return TryComp<DamageableComponent>(npc, out var damage) &&
               _thresholds.TryGetIncapPercentage(npc, damage.TotalDamage, out var hurt)
            ? hurt.Value.Float()
            : 0f;
    }

    private bool IsBleeding(EntityUid npc)
    {
        return TryComp<BloodstreamComponent>(npc, out var blood) && blood.BleedAmount > 0f;
    }

    public bool SeesEnemy(EntityUid npc)
    {
        if (!TryComp<HTNComponent>(npc, out var htn))
            return false;

        var range = htn.Blackboard.GetValueOrDefault<float>(htn.Blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
        foreach (var hostile in _factions.GetNearbyHostiles(npc, range))
        {
            if (_mobState.IsAlive(hostile) && _examine.InRangeUnOccluded(npc, hostile, range))
                return true;
        }

        return false;
    }

    private void Apply(EntityUid npc, NpcTreatment treatment)
    {
        treatment.Applied = true;
        if (TryComp<InjectorComponent>(treatment.Item, out var injector) && IsDrawing(injector))
            _injectors.ToggleMode((treatment.Item, injector), npc);

        if (HasComp<DefibrillatorComponent>(treatment.Item))
            _toggle.TryActivate(treatment.Item, npc);

        _interaction.InteractDoAfter(npc, treatment.Item, treatment.Patient, Transform(treatment.Patient).Coordinates, canReach: true);
        if (!TryComp<DoAfterComponent>(npc, out var actions))
            return;

        foreach (var action in actions.DoAfters.Values)
        {
            if (action.Args.Used != treatment.Item || action.Cancelled || action.Completed)
                continue;

            treatment.Action = action;
            return;
        }
    }

    private IEnumerable<EntityUid> Carried(EntityUid npc)
    {
        return _inventory.EnumerateCarried(npc).SelectMany(item => WithContents(item, ContainerDepth));
    }

    private IEnumerable<EntityUid> WithContents(EntityUid item, int depth)
    {
        yield return item;
        if (depth == 0 || !HasComp<StorageComponent>(item) && !HasComp<ItemSlotsComponent>(item))
            yield break;

        foreach (var container in _containers.GetAllContainers(item))
        {
            foreach (var inner in container.ContainedEntities.SelectMany(ent => WithContents(ent, depth - 1)))
                yield return inner;
        }
    }

    /// <summary>
    /// Picks the medicine that heals the most of the patient's damage per second of use.
    /// Without bleeding, a bandage is taken only when nothing else helps.
    /// </summary>
    private bool TryChooseItem(EntityUid npc, EntityUid patient, IEnumerable<EntityUid> items, bool quickOnly, out EntityUid item, out bool quick)
    {
        item = default;
        quick = false;
        if (!TryComp<DamageableComponent>(patient, out var damage))
            return false;

        var aid = CompOrNull<NpcFirstAidComponent>(npc);
        var best = 0f;
        var bleeding = IsBleeding(patient);
        var bandaging = false;
        foreach (var candidate in items.ToArray())
        {
            if (aid != null && aid.Useless.TryGetValue((candidate, patient), out var until) && _timing.CurTime < until)
                continue;

            var worth = GetWorth(npc, (patient, damage), candidate, out var time);
            var fast = time <= QuickTime && !HasComp<HealingComponent>(candidate);
            if (worth <= 0f || quickOnly && !fast)
                continue;

            var score = worth / Math.Max(0.5f, (float) time.TotalSeconds);
            var bandage = !bleeding && IsBandage(candidate);
            if (best > 0f && bandage != bandaging ? bandage : score <= best)
                continue;

            bandaging = bandage;

            best = score;
            item = candidate;
            quick = fast;
        }

        return best > 0f;
    }

    private float GetWorth(EntityUid npc, Entity<DamageableComponent> patient, EntityUid item, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (IsGone(item) || _tags.HasTag(item, EmergencyPen) || _tags.HasTag(item, SpacePen))
            return 0f;

        var self = patient.Owner == npc;

        if (TryComp<HealingComponent>(item, out var healing))
        {
            time = self
                ? healing.Delay * _healing.GetScaledHealingPenalty((patient.Owner, patient.Comp), healing.SelfHealPenaltyMultiplier)
                : healing.Delay;
            return GetTopicalWorth(patient, healing);
        }

        // Machines have a bloodstream too, but medicine does nothing for them or for the dead.
        if (_mobState.IsDead(patient) ||
            !TryComp<BloodstreamComponent>(patient, out var blood) || HasComp<SiliconComponent>(patient))
            return 0f;

        if (TryComp<InjectorComponent>(item, out var injector))
        {
            if (injector.IgnoreMobs ||
                HasComp<BlockInjectionComponent>(patient) ||
                !TryGetInjectMode(injector, out var mode) ||
                !_solutions.TryGetSolution(item, injector.SolutionName, out _, out var dose))
                return 0f;

            var amount = FixedPoint2.Min(injector.CurrentTransferAmount ?? dose.Volume, dose.Volume);
            var extra = FixedPoint2.Max(FixedPoint2.Zero, amount - mode.IgnoreDelayForVolume).Double();
            time = (mode.MobTime + mode.DelayPerVolume * extra) * (self ? mode.SelfModifier : 1f);
            return GetDoseWorth(patient, blood, dose, amount);
        }

        // Nobody is force-fed.
        if (self && HasComp<PillComponent>(item) && TryComp<EdibleComponent>(item, out var edible))
        {
            if (!_ingestion.HasMouthAvailable(patient, patient) ||
                !_solutions.TryGetSolution(item, edible.Solution, out _, out var dose))
                return 0f;

            time = edible.Delay;
            return GetDoseWorth(patient, blood, dose, dose.Volume);
        }

        return 0f;
    }

    private float GetTopicalWorth(Entity<DamageableComponent> patient, HealingComponent healing)
    {
        if (healing.DamageContainers is { } allowed &&
            patient.Comp.DamageContainerID is { } own &&
            !allowed.Contains(own))
            return 0f;

        var worth = 0f;
        foreach (var (type, change) in healing.Damage.DamageDict)
        {
            if (change < 0)
                worth += Math.Min(-change.Float(), GetDamage(patient, type));
        }

        if (healing.BloodlossModifier < 0f && IsBleeding(patient))
            worth += BleedingWorth;

        if (healing.ModifyBloodLevel < 0f && HasComp<BloodstreamComponent>(patient) && _blood.GetBloodLevel(patient.Owner) < LowBlood)
            worth += BloodWorth;

        return worth;
    }

    /// <summary>
    /// Healing minus harm of a dose. Counts what is already in the blood, so nobody gets an overdose.
    /// </summary>
    private float GetDoseWorth(Entity<DamageableComponent> patient, BloodstreamComponent blood, Solution dose, FixedPoint2 amount)
    {
        if (dose.Volume <= 0 || amount <= 0)
            return 0f;

        _solutions.TryGetSolution(patient.Owner, blood.BloodSolutionName, out _, out var inBlood);
        var share = amount.Float() / dose.Volume.Float();
        var worth = 0f;
        foreach (var (reagent, quantity) in dose.Contents)
        {
            if (!_prototypes.TryIndex<ReagentPrototype>(reagent.Prototype, out var proto) || proto.Metabolisms == null)
                continue;

            var given = quantity.Float() * share;
            var present = inBlood?.GetTotalPrototypeQuantity(reagent.Prototype).Float() ?? 0f;
            foreach (var metabolism in proto.Metabolisms.Values)
            {
                var cycles = given / Math.Max(0.05f, metabolism.MetabolismRate.Float());
                foreach (var effect in metabolism.Effects)
                {
                    if (!Applies(patient, effect, reagent.Prototype, given + present))
                        continue;

                    var (heals, harms) = GetEffect(patient, effect);
                    if (present < ActiveDose)
                        worth += heals * cycles;

                    worth -= harms * cycles;
                }
            }
        }

        return worth;
    }

    private bool Applies(EntityUid patient, EntityEffect effect, string reagent, float amount)
    {
        foreach (var condition in effect.Conditions ?? [])
        {
            var met = condition switch
            {
                // These two are asked about the blood and the organs, not about the NPC itself.
                ReagentCondition dose => (dose.Reagent.Id == reagent && amount >= dose.Min.Float() && amount <= dose.Max.Float()) != dose.Inverted,
                MetabolizerTypeCondition special => special.Inverted,
                _ => _conditions.TryCondition(patient, condition),
            };

            if (!met)
                return false;
        }

        return true;
    }

    private (float Heals, float Harms) GetEffect(Entity<DamageableComponent> patient, EntityEffect effect)
    {
        var heals = 0f;
        var harms = 0f;
        switch (effect)
        {
            case HealthChange change:
                foreach (var (type, amount) in change.Damage.DamageDict)
                {
                    if (amount > 0)
                        harms += amount.Float();
                    else if (GetDamage(patient, type) > 0f)
                        heals -= amount.Float();
                }

                break;
            case EvenHealthChange change:
                foreach (var (group, amount) in change.Damage)
                {
                    if (amount > 0)
                        harms += amount.Float();
                    else if (_prototypes.TryIndex(group, out var proto) && proto.DamageTypes.Any(type => GetDamage(patient, type) > 0f))
                        heals -= amount.Float();
                }

                break;
            case ModifyBleed bleed when bleed.Amount < 0f && IsBleeding(patient):
                heals -= bleed.Amount;
                break;
        }

        return (heals, harms);
    }

    private static float GetDamage(Entity<DamageableComponent> npc, string type)
    {
        return npc.Comp.Damage.DamageDict.TryGetValue(type, out var amount) ? amount.Float() : 0f;
    }

    private bool IsDrawing(InjectorComponent injector)
    {
        return _prototypes.TryIndex(injector.ActiveModeProtoId, out var mode) && mode.Behavior == InjectorBehavior.Draw;
    }

    /// <summary>
    /// The mode the injector works in when it is used: the current one, or the next one for a syringe set to draw.
    /// </summary>
    private bool TryGetInjectMode(InjectorComponent injector, out InjectorModePrototype mode)
    {
        mode = default!;
        foreach (var id in injector.AllowedModes.Prepend(injector.ActiveModeProtoId))
        {
            if (!_prototypes.TryIndex(id, out var found) || found.Behavior == InjectorBehavior.Draw)
                continue;

            mode = found;
            return true;
        }

        return false;
    }

    /// <summary>
    /// How much medicine is left. An unchanged amount after use means that the item did not work.
    /// </summary>
    private float GetAmount(EntityUid item)
    {
        if (IsGone(item))
            return 0f;

        if (TryComp<InjectorComponent>(item, out var injector))
            return _solutions.TryGetSolution(item, injector.SolutionName, out _, out var dose) ? dose.Volume.Float() : 0f;

        if (TryComp<EdibleComponent>(item, out var edible) && HasComp<PillComponent>(item))
            return _solutions.TryGetSolution(item, edible.Solution, out _, out var dose) ? dose.Volume.Float() : 0f;

        return TryComp<StackComponent>(item, out var stack) ? stack.Count : 1f;
    }

    private bool IsGone(EntityUid item)
    {
        return TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item);
    }
}
