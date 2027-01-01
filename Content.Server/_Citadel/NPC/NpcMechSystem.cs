using System.Linq;
using System.Numerics;
using Content.Server.Mech.Components;
using Content.Server.Mech.Systems;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos;
using Content.Shared.CombatMode;
using Content.Shared.Examine;
using Content.Shared.Mech.Components;
using Content.Shared.Mech.EntitySystems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Puts a pilot into the mech and fights with its weapons. Walking with the squad is the usual squad plan.
/// </summary>
public sealed class NpcMechSystem : EntitySystem
{
    private const float MeleeReach = 1.7f;
    private const float GunRange = 5f;
    private const float SplashRange = 4f;
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan WeaponTime = TimeSpan.FromSeconds(4);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly MechSystem _mechs = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private TimeSpan _nextTick;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextTick)
            return;

        _nextTick = _timing.CurTime + TickInterval;
        var all = new List<Entity<NpcMechComponent, MechComponent>>();
        var query = EntityQueryEnumerator<NpcMechComponent, MechComponent>();
        while (query.MoveNext(out var uid, out var npc, out var mech))
        {
            all.Add((uid, npc, mech));
        }

        foreach (var ent in all)
        {
            if (ent.Comp1.Pilot == null)
                Crew(ent);

            if (!ent.Comp1.Manned)
                continue;

            if (TerminatingOrDeleted(ent))
                continue;

            if (ent.Comp2.Broken || ent.Comp1.Pilot is not { } pilot || pilot != ent.Comp2.PilotSlot.ContainedEntity || !_mobState.IsAlive(pilot))
                Abandon(ent);
            else
                _mechs.TryChangeEnergy(ent, ent.Comp1.Recharge, ent.Comp2);
        }
    }

    /// <summary>
    /// Installs the weapons and seats the pilot. Does nothing the second time.
    /// </summary>
    public EntityUid? Crew(EntityUid uid)
    {
        if (!TryComp<NpcMechComponent>(uid, out var npc) || !TryComp<MechComponent>(uid, out var mech))
            return null;

        if (npc.Pilot != null)
            return npc.Pilot;

        if (npc.Kits.Count > 0)
        {
            foreach (var item in _random.Pick(npc.Kits).Equipment)
            {
                _mechs.InsertEquipment(uid, SpawnNextToOrDrop(item, uid), mech);
            }
        }

        // A new cabin holds no air at all, and the intake needs time to fill it.
        if (TryComp<MechAirComponent>(uid, out var cabin) && cabin.Air.TotalMoles <= 0f)
        {
            var moles = Atmospherics.OneAtmosphere * cabin.Air.Volume / (Atmospherics.R * Atmospherics.T20C);
            cabin.Air.Temperature = Atmospherics.T20C;
            cabin.Air.AdjustMoles(Gas.Oxygen, moles * Atmospherics.OxygenStandard);
            cabin.Air.AdjustMoles(Gas.Nitrogen, moles * Atmospherics.NitrogenStandard);
        }

        var pilot = SpawnNextToOrDrop(npc.PilotPrototype, uid);
        npc.Pilot = pilot;
        if (!_mechs.TryInsert(uid, pilot, mech))
        {
            _debug.LogAction(uid, "mech-no-pilot", pilot);
            return pilot;
        }

        // The seat passes the pilot's empty input on to the mech, and that would stop the mech's own steps.
        RemComp<RelayInputMoverComponent>(pilot);
        if (TryComp<HTNComponent>(pilot, out var htn))
        {
            _htn.SetHTNEnabled((pilot, htn), false);
            _npc.SleepNPC(pilot, htn);
        }

        _blocker.UpdateCanMove(uid);
        npc.Manned = true;
        _npc.WakeNPC(uid);
        _debug.LogAction(uid, "mech-manned", pilot, string.Join(", ", mech.EquipmentContainer.ContainedEntities.Select(item => Prototype(item)?.ID)));
        return pilot;
    }

    /// <summary>
    /// The mech is broken, or somebody pulled the pilot out. The pilot goes on with the squad on foot.
    /// </summary>
    private void Abandon(Entity<NpcMechComponent, MechComponent> ent)
    {
        ent.Comp1.Manned = false;
        StopFight(ent);
        _npc.SleepNPC(ent);
        _debug.LogAction(ent, "mech-abandoned", ent.Comp1.Pilot);
        if (ent.Comp1.Pilot is not { } pilot || TerminatingOrDeleted(pilot) || !TryComp<HTNComponent>(pilot, out var htn))
            return;

        _htn.SetHTNEnabled((pilot, htn), true);
        if (!_mobState.IsAlive(pilot))
            return;

        _npc.WakeNPC(pilot, htn);
        if (TryComp<NpcSquadMemberComponent>(ent, out var member) && member.Squad is { } squad)
            _squads.AddMember(squad, pilot);
    }

    public bool SeesEnemy(EntityUid uid)
    {
        if (!TryComp<NpcMechComponent>(uid, out var npc) || !npc.Manned)
            return false;

        if (_timing.CurTime < npc.NextLook)
            return npc.Target is { } known && IsTarget(uid, known, npc.SightRange);

        npc.NextLook = _timing.CurTime + LookInterval;
        var origin = _transform.GetMapCoordinates(uid);
        npc.Target = null;
        var best = float.MaxValue;
        foreach (var hostile in _factions.GetNearbyHostiles(uid, npc.SightRange))
        {
            var distance = (_transform.GetMapCoordinates(hostile).Position - origin.Position).Length();
            if (distance >= best || !IsTarget(uid, hostile, npc.SightRange) || !_examine.InRangeUnOccluded(uid, hostile, npc.SightRange))
                continue;

            best = distance;
            npc.Target = hostile;
        }

        return npc.Target != null;
    }

    public void UpdateFight(EntityUid uid)
    {
        if (!TryComp<NpcMechComponent>(uid, out var npc) || npc.Target is not { } target || !TryComp<MechComponent>(uid, out var mech))
            return;

        _combat.SetInCombatMode(uid, true);
        var distance = (_transform.GetMapCoordinates(target).Position - _transform.GetMapCoordinates(uid).Position).Length();
        var weapon = ChooseWeapon((uid, npc, mech), target, distance);
        if (weapon != mech.CurrentSelectedEquipment)
        {
            mech.CurrentSelectedEquipment = weapon;
            Dirty(uid, mech);
            _debug.LogAction(uid, "mech-weapon", weapon, $"target={ToPrettyString(target)} distance={distance:0.0}");
        }

        if (weapon is { } gun && HasComp<GunComponent>(gun))
        {
            Recharge(gun);
            var ranged = EnsureComp<NPCRangedCombatComponent>(uid);
            ranged.Target = target;
            if (ranged.Status == CombatStatus.Unspecified)
                ranged.Status = CombatStatus.Normal;

            GoTo(uid, target, GunRange, distance);
            return;
        }

        // Without a blade the mech still has its fists.
        RemComp<NPCRangedCombatComponent>(uid);
        GoTo(uid, target, MeleeReach - 0.5f, distance);
        var blade = weapon ?? uid;
        if (distance <= MeleeReach && TryComp<MeleeWeaponComponent>(blade, out var melee))
            _melee.AttemptLightAttack(uid, blade, melee, target);
    }

    public void StopFight(EntityUid uid)
    {
        RemComp<NPCRangedCombatComponent>(uid);
        _steering.Unregister(uid);
        _combat.SetInCombatMode(uid, false);
    }

    private bool IsTarget(EntityUid uid, EntityUid target, float range)
    {
        return !TerminatingOrDeleted(target) && _mobState.IsAlive(target) && _transform.InRange(uid, target, range);
    }

    private void GoTo(EntityUid uid, EntityUid target, float range, float distance)
    {
        if (distance <= range && _examine.InRangeUnOccluded(uid, target, range + 1f))
        {
            _steering.Unregister(uid);
            return;
        }

        if (TryComp<NPCSteeringComponent>(uid, out var steering) && steering.Coordinates.EntityId == target && steering.Status != SteeringStatus.NoPath)
            return;

        steering = _steering.Register(uid, new EntityCoordinates(target, Vector2.Zero));
        steering.Range = range;
    }

    /// <summary>
    /// The blade up close, otherwise one of the guns for a few seconds and then another one.
    /// </summary>
    private EntityUid? ChooseWeapon(Entity<NpcMechComponent, MechComponent> ent, EntityUid target, float distance)
    {
        var weapons = ent.Comp2.EquipmentContainer.ContainedEntities;
        EntityUid? blade = weapons.Where(item => HasComp<MeleeWeaponComponent>(item) && !HasComp<GunComponent>(item)).Cast<EntityUid?>().FirstOrDefault();
        if (blade != null && distance <= MeleeReach)
            return blade;

        var guns = weapons.Where(item => HasComp<GunComponent>(item) && (!IsSplash(ent.Comp1, item) || IsSafe(ent, target, distance))).ToList();
        if (guns.Count == 0)
            return blade;

        if (ent.Comp2.CurrentSelectedEquipment is { } current && guns.Contains(current) && _timing.CurTime < ent.Comp1.NextWeapon)
            return current;

        ent.Comp1.NextWeapon = _timing.CurTime + WeaponTime;
        return _random.Pick(guns);
    }

    private bool IsSplash(NpcMechComponent npc, EntityUid weapon)
    {
        return Prototype(weapon)?.ID is { } id && npc.Splash.Contains(id);
    }

    private bool IsSafe(EntityUid uid, EntityUid target, float distance)
    {
        return distance >= SplashRange && !_squads.GetMates(uid).Any(mate => !TerminatingOrDeleted(mate) && _transform.InRange(mate, target, SplashRange));
    }

    /// <summary>
    /// The mech fills a weapon only when it shoots, and an empty one is never fired by an NPC.
    /// </summary>
    private void Recharge(EntityUid gun)
    {
        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref ammo);
        if (ammo.Count <= 1)
            RaiseLocalEvent(gun, new HandleMechEquipmentBatteryEvent());
    }
}
