using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ErpPanel;
using Content.Shared._Citadel.TentacleKudzu;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.TentacleKudzu;

/// <summary>
/// Tentacle kudzu slows anyone on it. Standing victims sometimes lose a large amount of stamina.
/// A downed victim with ERP enabled keeps taking stamina hits, is stripped, can be filled with a tentacle clump,
/// and is poked with panel interactions even while trying to stand.
/// No-ERP victims are only slowed.
/// </summary>
public sealed class TentacleKudzuSystem : EntitySystem
{
    private static readonly string[] StripSlots = ["jumpsuit", "underwear", "undershirt"];

    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedErpPanelSystem _erp = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _nextGrab = new();
    private readonly HashSet<EntityUid> _forcedDown = new();
    private TimeSpan _nextTick;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextTick)
            return;

        _nextTick = _timing.CurTime + TimeSpan.FromSeconds(1);

        var seen = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<TentacleKudzuComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var tentacle, out var xform))
        {
            if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
                continue;

            var tile = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
            foreach (var mob in _lookup.GetEntitiesInRange(uid, 0.6f))
            {
                if (!HasComp<MobStateComponent>(mob))
                    continue;

                var mobXform = Transform(mob);
                if (mobXform.GridUid != gridUid)
                    continue;

                if (_map.TileIndicesFor(gridUid, grid, mobXform.Coordinates) != tile)
                    continue;

                if (!seen.Add(mob))
                    continue;

                Affect(uid, tentacle, mob);
            }
        }

        if (_forcedDown.Count == 0 && _nextGrab.Count == 0)
            return;

        var stale = new List<EntityUid>();
        foreach (var mob in _forcedDown)
        {
            if (TerminatingOrDeleted(mob) || !_standing.IsDown(mob))
                stale.Add(mob);
        }

        foreach (var mob in stale)
            _forcedDown.Remove(mob);

        stale.Clear();
        foreach (var (mob, until) in _nextGrab)
        {
            if (TerminatingOrDeleted(mob) || until <= _timing.CurTime)
                stale.Add(mob);
        }

        foreach (var mob in stale)
            _nextGrab.Remove(mob);
    }

    private void Affect(EntityUid kudzu, TentacleKudzuComponent tentacle, EntityUid mob)
    {
        // Slowing is handled by SpeedModifierContacts. No-ERP victims are otherwise left alone.
        if (IsErpDisabled(mob))
            return;

        if (!_mobState.IsAlive(mob))
            return;

        var down = _standing.IsDown(mob);
        if (down || _random.Prob(tentacle.StaminaChance))
            HitStamina(kudzu, tentacle, mob);

        if (!down || _mobState.IsIncapacitated(mob))
            return;

        if (_forcedDown.Add(mob))
        {
            _stun.TryKnockdown(mob, tentacle.KnockdownDuration, refresh: true, autoStand: true, drop: false, force: true);
            _popup.PopupEntity(Loc.GetString("tentacle-kudzu-grab", ("target", mob)), mob, mob);
        }

        StripClothes(mob);
        TryInsertClumps(tentacle, mob);

        if (_nextGrab.TryGetValue(mob, out var next) && next > _timing.CurTime)
            return;

        var interaction = PickInteraction(tentacle, mob);
        if (interaction == null)
            return;

        if (_erp.TryProccessForcedInteraction(kudzu, mob, interaction))
            _nextGrab[mob] = _timing.CurTime + tentacle.GrabCooldown;
    }

    private void HitStamina(EntityUid kudzu, TentacleKudzuComponent tentacle, EntityUid mob)
    {
        if (!TryComp<StaminaComponent>(mob, out var stamina))
            return;

        var current = _stamina.GetStaminaDamage(mob, stamina);
        if (stamina.Critical || current >= tentacle.StaminaCap)
            return;

        var roll = _random.NextFloat(tentacle.StaminaDamageMin, tentacle.StaminaDamageMax);
        var damage = Math.Min(roll, tentacle.StaminaCap - current);
        if (damage <= 0f)
            return;

        _stamina.TakeStaminaDamage(mob, damage, stamina, source: kudzu);
    }

    private void StripClothes(EntityUid mob)
    {
        if (!HasComp<InventoryComponent>(mob))
            return;

        var stripped = false;
        foreach (var slot in StripSlots)
        {
            if (!_inventory.HasSlot(mob, slot))
                continue;

            if (_inventory.TryUnequip(mob, slot, silent: true, force: true))
                stripped = true;
        }

        if (stripped)
            _popup.PopupEntity(Loc.GetString("tentacle-kudzu-strip", ("target", mob)), mob, mob);
    }

    private void TryInsertClumps(TentacleKudzuComponent tentacle, EntityUid mob)
    {
        if (CanWearGroinClump(mob))
            TryInsertClump(tentacle, mob, "groin");

        TryInsertClump(tentacle, mob, "plug");
    }

    private void TryInsertClump(TentacleKudzuComponent tentacle, EntityUid mob, string slot)
    {
        if (!_inventory.HasSlot(mob, slot))
            return;

        if (_inventory.TryGetSlotEntity(mob, slot, out _))
            return;

        if (!_random.Prob(tentacle.ClumpChance))
            return;

        var clump = SpawnAtPosition(tentacle.ClumpPrototype, Transform(mob).Coordinates);
        if (_inventory.TryEquip(mob, clump, slot, silent: true, force: true))
        {
            _popup.PopupEntity(Loc.GetString("tentacle-kudzu-clump", ("target", mob)), mob, mob);
            return;
        }

        QueueDel(clump);
    }

    private bool CanWearGroinClump(EntityUid mob)
    {
        return TryComp<HumanoidAppearanceComponent>(mob, out var humanoid)
               && humanoid.Sex is Sex.Female or Sex.Futanari;
    }

    private string? PickInteraction(TentacleKudzuComponent tentacle, EntityUid mob)
    {
        var available = new List<string>();
        foreach (var id in tentacle.Interactions)
        {
            if (_erp.TargetMeetsRequirements(mob, id))
                available.Add(id);
        }

        if (available.Count == 0)
            return null;

        return _random.Pick(available);
    }

    private bool IsErpDisabled(EntityUid mob)
    {
        return TryComp<ErpStatusComponent>(mob, out var status) && status.Preference == ErpPreference.No;
    }
}
