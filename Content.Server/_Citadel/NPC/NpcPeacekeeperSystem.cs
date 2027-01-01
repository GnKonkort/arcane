using Content.Shared._Citadel.NPC;
using Content.Shared.Armor;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Security.Components;
using Content.Shared.Tools.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Tells hired guards which players are enemies: an agent with a weapon in the hands, in armor, or wanted by the security.
/// Until then an agent looks like anybody else. Everybody who is not an agent is left alone.
/// </summary>
public sealed class NpcPeacekeeperSystem : EntitySystem
{
    private const string Side = "NanoTrasen";

    /// <summary>
    /// A blow like that is not made with a pen. Tools do not count, half the crew walks around with a crowbar.
    /// </summary>
    private const float WeaponDamage = 10f;

    /// <summary>
    /// Clothes that let through more than this are not armor.
    /// </summary>
    private const float ArmorLimit = 0.85f;
    private static readonly string[] ArmorTypes = ["Piercing", "Slash", "Heat", "Blunt"];
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Hiding the gun around the corner does not help at once.
    /// </summary>
    private static readonly TimeSpan Memory = TimeSpan.FromSeconds(20);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _seen = new();
    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<SelectiveHostilityComponent, DamageChangedEvent>(OnDamage);
    }

    /// <summary>
    /// An agent that attacks a guard has shown what it is, with or without a weapon.
    /// </summary>
    private void OnDamage(Entity<SelectiveHostilityComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased && args.Origin is { } attacker && IsAgent(attacker))
            Accuse(attacker, "attack");
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        var guards = EntityQueryEnumerator<SelectiveHostilityComponent>();
        if (!guards.MoveNext(out _, out _))
        {
            _seen.Clear();
            return;
        }

        var people = EntityQueryEnumerator<HumanoidAppearanceComponent, MindContainerComponent, NpcFactionMemberComponent>();
        while (people.MoveNext(out var uid, out _, out var mind, out _))
        {
            if (!mind.HasMind || !_mobState.IsAlive(uid) || !IsAgent(uid))
                continue;

            if (IsWanted(uid))
                Accuse(uid, "wanted");
            else if (HasWeapon(uid))
                Accuse(uid, "weapon");
            else if (HasArmor(uid))
                Accuse(uid, "armor");
        }

        var guilty = new HashSet<EntityUid>();
        foreach (var (uid, until) in _seen)
        {
            if (_timing.CurTime < until && !TerminatingOrDeleted(uid))
                guilty.Add(uid);
            else
                _seen.Remove(uid);
        }

        guards = EntityQueryEnumerator<SelectiveHostilityComponent>();
        while (guards.MoveNext(out _, out var guard))
        {
            guard.Guilty = guilty;
        }
    }

    private void Accuse(EntityUid uid, string reason)
    {
        if (!_seen.ContainsKey(uid))
            _debug.LogAction(uid, "peacekeeper-target", extra: reason);
        _seen[uid] = _timing.CurTime + Memory;
    }

    private bool IsAgent(EntityUid uid)
    {
        return TryComp<NpcFactionMemberComponent>(uid, out var member)
            && member.Factions.Count > 0
            && _factions.IsFactionHostile(Side, (uid, member))
            && !_factions.IsMember((uid, member), Side);
    }

    private bool IsWanted(EntityUid uid)
    {
        return TryComp<CriminalRecordComponent>(uid, out var record)
            && record.StatusIcon.Id is "SecurityIconWanted" or "SecurityIconHostile" or "SecurityIconDangerous" or "SecurityIconEliminated";
    }

    private bool HasWeapon(EntityUid uid)
    {
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (HasComp<GunComponent>(held))
                return true;

            if (!HasComp<ToolComponent>(held) && TryComp<MeleeWeaponComponent>(held, out var melee) && melee.Damage.GetTotal() >= WeaponDamage)
                return true;
        }

        return false;
    }

    private bool HasArmor(EntityUid uid)
    {
        if (!_inventory.TryGetSlotEntity(uid, "outerClothing", out var worn) || !TryComp<ArmorComponent>(worn, out var armor))
            return false;

        var modifiers = armor.Modifiers;
        foreach (var type in ArmorTypes)
        {
            if (modifiers.Coefficients.TryGetValue(type, out var left) && left < ArmorLimit)
                return true;
        }

        return false;
    }
}
