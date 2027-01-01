using System.Linq;
using Content.Goobstation.Common.Changeling;
using Content.Goobstation.Shared.Changeling.Components;
using Content.Server._Arcane.Changeling.Components;
using Content.Server._Citadel.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Actions;
using Content.Shared.Actions.Events;
using Content.Shared.Damage.Components;
using Content.Shared.Forensics.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The changeling among the visitors. It waits until somebody is alone, attacks, absorbs the victim, takes its looks, and
/// goes back to the life of a guest. The abilities are those of a player changeling, with their costs and cooldowns;
/// this code only decides when to use them.
/// </summary>
public sealed partial class StationVisitorTraitorSystem
{
    private const string Blade = "ActionToggleArmblade";
    private const string Shield = "ActionToggleOrganicShield";
    private const string Armor = "ActionToggleChitinousArmor";
    private const string Shriek = "ActionShriekResonant";
    private const string Fleshmend = "ActionFleshmend";
    private const string MuteSting = "ActionStingMute";
    private const string BlindSting = "ActionStingBlind";
    private const string Absorb = "ActionAbsorbDNA";
    private const string Stasis = "ActionRegenerativeStasis";

    private static readonly string[] ExtraAbilities = [Blade, Shield, Armor, Shriek, Fleshmend, MuteSting, BlindSting];
    private static readonly string[] ArmorSlots = ["head", "outerClothing"];

    /// <summary>
    /// Chemicals that the stings leave for absorbing the victim.
    /// </summary>
    private const float AbsorbReserve = 25f;
    private const float StingCost = 25f;

    private const float WitnessRange = 9f;
    private const float AmbushRange = 6f;
    private const float StingRange = 1.4f;
    private const float ShriekRange = 2.5f;
    private const float GiveUpRange = 20f;
    private const int ShriekEnemies = 2;
    private const int MealLimit = 4;

    /// <summary>
    /// Damage compared to what puts it into a critical state.
    /// </summary>
    private const float MendDamage = 0.4f;
    private const float UnmaskDamage = 0.4f;

    private static readonly TimeSpan HuntInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan PreyPause = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan AbilityPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AttackTime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan SkipTime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CalmTime = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan MinHide = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MaxHide = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ShortHide = TimeSpan.FromSeconds(40);

    [Dependency] private readonly InventorySystem _slots = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _humanoids = default!;

    private TimeSpan _nextHunt;

    private void BecomeChangeling(EntityUid uid)
    {
        EnsureComp<ChangelingComponent>(uid);

        // Keeps it from picking up guns, and brings the blade into the active hand.
        EnsureComp<NpcBrawlerComponent>(uid);
        foreach (var ability in ExtraAbilities)
        {
            // A player has to absorb somebody first. An NPC has no evolution shop, so it gets everything at once.
            if (_actions.AddAction(uid, ability) is { } action && TryComp<ChangelingActionComponent>(action, out var limits))
                limits.RequireAbsorbed = 0;
        }

        var ling = EnsureComp<StationVisitorChangelingComponent>(uid);
        if (TryComp<NpcFactionMemberComponent>(uid, out var side))
            ling.GuestFactions = new(side.Factions);
    }

    private void UpdateChangelings()
    {
        var now = _timing.CurTime;
        if (now < _nextHunt)
            return;

        _nextHunt = now + HuntInterval;
        var lings = new List<Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent>>();
        var query = EntityQueryEnumerator<StationVisitorTraitorComponent, StationVisitorChangelingComponent>();
        while (query.MoveNext(out var uid, out var traitor, out var ling))
        {
            lings.Add((uid, traitor, ling));
        }

        foreach (var ent in lings)
        {
            if (!_mobState.IsAlive(ent))
                UpdateDown(ent);
            else if (ent.Comp2.Down)
                Rise(ent);
            else if (ent.Comp2.HideFor is { } time)
                Hide(ent, time);
            else if (ent.Comp2.AttackUntil != null)
                UpdateAttack(ent);
            else if (ent.Comp1.Exposed)
                UpdateOpenFight(ent);
            else if (ent.Comp1.Hidden)
                UpdateHidden(ent);
            else
                UpdateStalking(ent);
        }
    }

    #region Life and death

    private void UpdateDown(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var ling = ent.Comp2;
        if (!ling.Down)
        {
            ling.Down = true;
            EndAttack(ent, skip: false);
            ling.Meal = null;
            ling.HideFor = null;
            ling.NextAbility = _timing.CurTime + AbilityPause;
            _debug.LogAction(ent, "ling-down");
        }

        if (_timing.CurTime < ling.NextAbility || HasComp<AbsorbedComponent>(ent))
            return;

        // In a critical state this starts the stasis. In the stasis it ends it, once the cooldown is over.
        ling.NextAbility = _timing.CurTime + AbilityPause * 2;
        TryUse(ent, Stasis);
    }

    private void Rise(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        ent.Comp2.Down = false;
        _debug.LogAction(ent, "ling-rise");
        if (ent.Comp1.Exposed)
            return;

        // Whoever watches a corpse get up will not take it for a guest again.
        if (HasWitness(ent, ent))
            Expose((ent.Owner, ent.Comp1));
        else
            Hide(ent, ShortHide);
    }

    private void Hide(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent, TimeSpan time)
    {
        var (uid, traitor, ling) = ent;
        PutAwayBody(ent);
        if (traitor.Exposed)
        {
            traitor.Exposed = false;
            _factions.ClearFactions(uid, dirty: false);
            _factions.AddFactions(uid, ling.GuestFactions);
        }

        ling.Prey = null;
        ling.Meal = null;
        ling.MealTries = 0;
        ling.HideFor = null;
        ling.HideUntil = _timing.CurTime + time;
        traitor.Hidden = true;
        _visitors.PutOnMask(uid);
        _debug.LogAction(uid, "ling-hide", extra: $"time={time.TotalSeconds:0}s");
    }

    private void StopHiding(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        if (!ent.Comp1.Hidden || !TryComp<StationVisitorComponent>(ent, out var visitor))
            return;

        // The visitor's systems must end their business before they stop looking at it.
        _visitors.DropMask((ent.Owner, visitor));
        ent.Comp1.Hidden = false;
    }

    private void UpdateHidden(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var ling = ent.Comp2;
        var now = _timing.CurTime;
        if (now < ling.HideUntil || now < ling.NextSearch || _stations.GetOwningStation(ent) == null)
            return;

        ling.NextSearch = now + PreyPause;
        if (!GetPrey(ent).Any(prey => IsLonely(ent, prey)))
            return;

        StopHiding(ent);
        ling.NextSearch = TimeSpan.Zero;
        _debug.LogAction(ent, "ling-hunt");
    }

    #endregion

    #region Hunt

    private bool FindPrey(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var ling = ent.Comp2;
        if (ent.Comp1.Hidden || ling.HideFor != null)
            return false;

        if (ling.Meal is { } meal)
        {
            if (IsPrey(ent, meal) && IsHelpless(meal) && ling.MealTries < MealLimit)
            {
                _visitors.SetMoveTarget(ent, Transform(meal).Coordinates);
                return true;
            }

            Skip(ling, meal);
            ling.Meal = null;
        }

        // After an open fight it first waits until nobody is after it.
        if (ent.Comp1.Exposed || _timing.CurTime < ling.NextSearch || !TryComp<StationVisitorDriveComponent>(ent, out var drive))
            return false;

        ling.NextSearch = _timing.CurTime + PreyPause;
        var prey = GetPrey(ent).Where(option => IsLonely(ent, option)).ToList();
        if (prey.Count > 0 && _paths.GetReach(ent) is { } reach)
        {
            foreach (var option in prey)
            {
                var place = Transform(option).Coordinates;
                if (!_paths.CanReach(reach, place))
                {
                    Skip(ling, option);
                    continue;
                }

                ling.Prey = option;
                _visitors.SetMoveTarget(ent, place);
                drive.Route = _paths.GetStops(reach, place, StopDistance);
                _debug.LogAction(ent, "ling-prey", option, $"walks={drive.Route.Count}");
                return true;
            }
        }

        ling.HideFor = ShortHide;
        return false;
    }

    private VisitorStep HuntStep(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var (uid, traitor, ling) = ent;
        if (traitor.Placing is { } action)
        {
            if (action is { Cancelled: false, Completed: false })
                return VisitorStep.Running;

            traitor.Placing = null;
            if (ling.Meal is not { } eaten || !HasComp<ChangelingDrainedComponent>(eaten) && !HasComp<AbsorbedComponent>(eaten))
                return VisitorStep.Failed;

            TakeLooks(uid, eaten);
            ling.HideFor = _random.Next(MinHide, MaxHide);
            return VisitorStep.Done;
        }

        // It came to where the victim was. If the victim is gone, the next search picks somebody again.
        if (ling.Meal is not { } meal)
        {
            ling.Prey = null;
            return VisitorStep.Done;
        }

        ling.MealTries++;
        if (!IsPrey(ent, meal) || !IsHelpless(meal) || !TryUse(uid, Absorb, meal))
            return VisitorStep.Failed;

        traitor.Placing = FindAction<Content.Goobstation.Shared.Changeling.Actions.AbsorbDNADoAfterEvent>(uid);
        _debug.LogAction(uid, "ling-absorb", meal, $"started={traitor.Placing != null}");
        return traitor.Placing != null ? VisitorStep.Running : VisitorStep.Failed;
    }

    private void UpdateStalking(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var ling = ent.Comp2;
        if (ling.Meal != null)
            return;

        // The chosen victim comes first, but anybody alone in the dark corner will do.
        if (ling.Prey is { } chosen && IsInReach(ent, chosen) && IsLonely(ent, chosen))
        {
            StartAttack(ent, chosen);
            return;
        }

        foreach (var other in GetPrey(ent).TakeWhile(prey => IsNear(ent, prey, AmbushRange)))
        {
            if (!IsInReach(ent, other) || !IsLonely(ent, other))
                continue;

            StartAttack(ent, other);
            return;
        }
    }

    private void StartAttack(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent, EntityUid prey)
    {
        var ling = ent.Comp2;
        ling.Prey = prey;
        if (IsHelpless(prey))
        {
            ling.Meal = prey;
            ling.MealTries = 0;
            _visitors.EndPlan(ent);
            return;
        }

        ling.AttackUntil = _timing.CurTime + AttackTime;
        ling.NextAbility = TimeSpan.Zero;
        _factions.AggroEntity(ent.Owner, prey);
        _visitors.EndPlan(ent);
        _debug.LogAction(ent, "ling-attack", prey);
    }

    private void UpdateAttack(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var (uid, traitor, ling) = ent;
        if (ling.Prey is not { } prey || !IsPrey(ent, prey) || _timing.CurTime > ling.AttackUntil || !IsNear(uid, prey, GiveUpRange))
        {
            EndAttack(ent, skip: true);
            if (!traitor.Exposed)
                Hide(ent, ShortHide);

            return;
        }

        if (IsHelpless(prey))
        {
            EndAttack(ent, skip: false);
            ling.Meal = prey;
            ling.MealTries = 0;
            return;
        }

        // Stings first: a silent victim cannot call for help.
        if (_timing.CurTime < ling.NextAbility)
            return;

        var close = IsNear(uid, prey, StingRange) && _examine.InRangeUnOccluded(uid, prey, StingRange);
        if (close && Chemicals(uid) >= StingCost + AbsorbReserve && (TryUseOnce(ling, uid, MuteSting, prey) || TryUseOnce(ling, uid, BlindSting, prey)))
        {
            ling.NextAbility = _timing.CurTime + AbilityPause;
            return;
        }

        if (traitor.Exposed)
            UpdateOpenFight(ent);
        else if (!IsGrown(uid, Blade) && TryUse(uid, Blade))
            ling.NextAbility = _timing.CurTime + AbilityPause;
    }

    private void EndAttack(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent, bool skip)
    {
        var ling = ent.Comp2;
        if (ling.AttackUntil == null)
            return;

        ling.AttackUntil = null;
        ling.Stung.Clear();
        if (ling.Prey is { } prey)
        {
            if (!TerminatingOrDeleted(prey))
                _factions.DeAggroEntity(ent.Owner, prey);

            if (skip)
                Skip(ling, prey);
        }

        ling.Prey = null;
        _visitors.EndPlan(ent);
        _debug.LogAction(ent, "ling-attack-end", extra: $"skip={skip}");
    }

    private void Skip(StationVisitorChangelingComponent ling, EntityUid prey)
    {
        ling.Skipped[prey] = _timing.CurTime + SkipTime;
    }

    /// <summary>
    /// Possible victims on the same grid, the nearest first.
    /// </summary>
    private IEnumerable<EntityUid> GetPrey(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var grid = Transform(ent).GridUid;
        var origin = _transform.GetMapCoordinates(ent);
        var options = new List<(EntityUid Uid, float Distance)>();
        var query = EntityQueryEnumerator<AbsorbableComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var xform))
        {
            if (grid != null && xform.GridUid == grid && IsPrey(ent, uid))
                options.Add((uid, (_transform.GetMapCoordinates(uid, xform).Position - origin.Position).Length()));
        }

        return options.OrderBy(option => option.Distance).Select(option => option.Uid);
    }

    private bool IsPrey(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent, EntityUid uid)
    {
        return uid != ent.Owner &&
               !TerminatingOrDeleted(uid) &&
               HasComp<AbsorbableComponent>(uid) &&
               !HasComp<PartialAbsorbableComponent>(uid) &&
               !HasComp<AbsorbedComponent>(uid) &&
               !HasComp<ChangelingDrainedComponent>(uid) &&
               !HasComp<ChangelingIdentityComponent>(uid) &&
               TryComp<HumanoidAppearanceComponent>(uid, out var looks) &&
               _proto.TryIndex(ent.Comp1.Role, out var role) &&
               !role.BlacklistSpecies.Contains(looks.Species) &&
               Transform(uid).MapID == Transform(ent).MapID &&
               !_containers.IsEntityOrParentInContainer(uid) &&
               !(ent.Comp2.Skipped.TryGetValue(uid, out var until) && _timing.CurTime < until);
    }

    private bool IsHelpless(EntityUid uid)
    {
        return _mobState.IsIncapacitated(uid);
    }

    private bool IsLonely(EntityUid ling, EntityUid prey)
    {
        return !HasWitness(prey, ling);
    }

    /// <summary>
    /// True when a conscious humanoid, other than the two, sees the place.
    /// </summary>
    private bool HasWitness(EntityUid place, EntityUid ling)
    {
        var spot = _transform.GetMapCoordinates(place);
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var state, out var xform))
        {
            if (uid == place || uid == ling || xform.MapID != spot.MapId || state.CurrentState != MobState.Alive)
                continue;

            if ((_transform.GetMapCoordinates(uid, xform).Position - spot.Position).Length() <= WitnessRange &&
                _examine.InRangeUnOccluded(uid, place, WitnessRange))
                return true;
        }

        return false;
    }

    private bool IsNear(EntityUid uid, EntityUid other, float range)
    {
        return _transform.InRange(uid, other, range);
    }

    private bool IsInReach(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent, EntityUid prey)
    {
        return IsPrey(ent, prey) && IsNear(ent, prey, AmbushRange) && _examine.InRangeUnOccluded(ent.Owner, prey, AmbushRange);
    }

    #endregion

    #region Open fight

    private void UpdateOpenFight(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        var (uid, _, ling) = ent;
        var now = _timing.CurTime;
        if (_guns.IsAlert(uid, FightRange))
        {
            ling.LastEnemy = now;
        }
        else if (now > ling.LastEnemy + CalmTime)
        {
            // The enemies are gone. A body nearby is still worth the time, otherwise it pretends again.
            if (ling.Meal == null)
                Hide(ent, ShortHide);

            return;
        }

        if (now < ling.NextAbility || now > ling.LastEnemy + AbilityPause)
            return;

        ling.NextAbility = now + AbilityPause;
        var enemies = _factions.GetNearbyHostiles(uid, ShriekRange).Count(enemy => _mobState.IsAlive(enemy));
        _ = GetDamage(uid) >= MendDamage && TryUse(uid, Fleshmend) ||
            enemies >= ShriekEnemies && TryUse(uid, Shriek) ||
            !IsGrown(uid, Blade) && TryUse(uid, Blade) ||
            !IsGrown(uid, Shield) && TryUse(uid, Shield) ||
            !IsGrown(uid, Armor) && TryGrowArmor(ent);
    }

    private bool TryGrowArmor(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        if (!CanUse(ent, Armor, out _))
            return false;

        foreach (var slot in ArmorSlots)
        {
            if (_slots.TryGetSlotEntity(ent, slot, out var worn) && _slots.TryUnequip(ent, slot, silent: true, force: true))
            {
                ent.Comp2.Clothes[slot] = worn.Value;
                _inventory.TryStore(ent, worn.Value);
            }
        }

        return TryUse(ent, Armor);
    }

    /// <summary>
    /// Takes back the blade, the shield, and the armor, and puts the clothes on again.
    /// </summary>
    private void PutAwayBody(Entity<StationVisitorTraitorComponent, StationVisitorChangelingComponent> ent)
    {
        if (!TryComp<ChangelingIdentityComponent>(ent, out var body))
            return;

        foreach (var item in body.Equipment.Values.ToArray())
        {
            Del(item);
        }

        body.Equipment.Clear();
        foreach (var item in body.ActiveArmor?.ToArray() ?? [])
        {
            Del(item);
        }

        body.ActiveArmor = null;
        foreach (var (slot, item) in ent.Comp2.Clothes)
        {
            if (!TerminatingOrDeleted(item) && _transform.InRange(ent.Owner, item, StingRange))
                _slots.TryEquip(ent, item, slot, silent: true, force: true);
        }

        ent.Comp2.Clothes.Clear();
    }

    private bool IsGrown(EntityUid uid, string ability)
    {
        if (!TryComp<ChangelingIdentityComponent>(uid, out var body))
            return false;

        return ability switch
        {
            Blade => body.Equipment.ContainsKey("ArmBladeChangeling"),
            Shield => body.Equipment.ContainsKey("ChangelingShield"),
            _ => body.ActiveArmor != null,
        };
    }

    /// <summary>
    /// Damage as a part of what puts the mob into a critical state.
    /// </summary>
    private float GetDamage(EntityUid uid)
    {
        return TryComp<DamageableComponent>(uid, out var damage) &&
               _thresholds.TryGetIncapThreshold(uid, out var limit) &&
               limit.Value > 0
            ? damage.TotalDamage.Float() / limit.Value.Float()
            : 0f;
    }

    #endregion

    #region Abilities

    private float Chemicals(EntityUid uid)
    {
        return TryComp<ChangelingChemicalComponent>(uid, out var chemicals) ? chemicals.ResourceData?.CurrentAmount ?? 0f : 0f;
    }

    private bool TryUseOnce(StationVisitorChangelingComponent ling, EntityUid uid, string ability, EntityUid target)
    {
        return !ling.Stung.Contains(ability) && TryUse(uid, ability, target) && ling.Stung.Add(ability);
    }

    /// <summary>
    /// Uses an ability the way a player does: with its cooldown, its price, and its limits.
    /// </summary>
    private bool TryUse(EntityUid uid, string ability, EntityUid? target = null)
    {
        if (!CanUse(uid, ability, out var action))
            return false;

        if (target != null)
            _actions.SetEventTarget(action, target.Value);

        _actions.PerformAction(uid, action, predicted: false);
        _debug.LogAction(uid, "ling-ability", target, ability);
        return true;
    }

    private bool CanUse(EntityUid uid, string ability, out Entity<Content.Shared.Actions.Components.ActionComponent> action)
    {
        action = _actions.GetActions(uid).FirstOrDefault(option => Prototype(option)?.ID == ability);
        if (!action.Owner.IsValid() || !_actions.ValidAction(action))
            return false;

        var attempt = new ActionAttemptEvent(uid);
        RaiseLocalEvent(action, ref attempt);
        return !attempt.Cancelled;
    }

    private void TakeLooks(EntityUid uid, EntityUid victim)
    {
        _humanoids.CloneAppearance(victim, uid);
        if (TryComp<DnaComponent>(victim, out var dna) && TryComp<DnaComponent>(uid, out var ownDna))
        {
            ownDna.DNA = dna.DNA;
            Dirty(uid, ownDna);
        }

        if (TryComp<FingerprintComponent>(victim, out var prints) && TryComp<FingerprintComponent>(uid, out var ownPrints))
        {
            ownPrints.Fingerprint = prints.Fingerprint;
            Dirty(uid, ownPrints);
        }

        _visitors.Rename(uid, Name(victim));
        _debug.LogAction(uid, "ling-transform", victim);
    }

    #endregion
}
