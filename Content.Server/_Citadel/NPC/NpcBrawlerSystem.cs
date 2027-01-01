using System.Linq;
using Content.Shared.Blocking;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Readies and puts away the weapons of NPCs that fight hand to hand. The fight itself is the usual melee plan.
/// </summary>
public sealed class NpcBrawlerSystem : EntitySystem
{
    private static readonly ProtoId<ReagentPrototype> Stimulant = "Stimulants";
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(3);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;
    [Dependency] private readonly NpcFirstAidSystem _aid = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedWieldableSystem _wieldable = default!;

    public bool IsBrawler(EntityUid npc)
    {
        return HasComp<NpcBrawlerComponent>(npc);
    }

    /// <summary>
    /// True when a weapon or a shield is not ready, or a stimulant is due.
    /// </summary>
    public bool NeedsReady(EntityUid npc)
    {
        if (!TryComp<NpcBrawlerComponent>(npc, out var brawler) || _timing.CurTime < brawler.NextTry)
            return false;

        return TryFindWeapon(npc, out var weapon) && (_hands.GetActiveItem(npc) != weapon || !IsReady(weapon)) ||
               TryFindShield(npc, out var shield) && (!_inventory.IsHolding(npc, shield) || !IsReady(shield)) ||
               TryFindStimulant(npc, out _);
    }

    public void GetReady(EntityUid npc)
    {
        if (!TryComp<NpcBrawlerComponent>(npc, out var brawler))
            return;

        // The microinjector works at once, so it does not need a hand of its own.
        if (TryFindStimulant(npc, out var pen))
        {
            _interaction.InteractDoAfter(npc, pen, npc, Transform(npc).Coordinates, canReach: true);
            _debug.LogAction(npc, "brawler-stim", pen);
        }

        if (TryFindShield(npc, out var shield) && _inventory.TryBringToHand(npc, shield))
            _toggle.TryActivate(shield, npc, predicted: false);

        if (TryFindWeapon(npc, out var weapon))
        {
            if (HasComp<WieldableComponent>(weapon))
                _inventory.TryFreeHandsExcept(npc, weapon);

            if (_inventory.TryBringToHand(npc, weapon) && _hands.TrySelect(npc, weapon))
                Activate(npc, weapon);
        }

        if (NeedsReady(npc))
            brawler.NextTry = _timing.CurTime + RetryPause;

        _debug.LogAction(npc, "brawler-ready");
    }

    public bool IsArmed(EntityUid npc)
    {
        return IsBrawler(npc) && HeldGear(npc).Any(item => _inventory.CanStore(npc, item) || IsReady(item) && HasComp<ItemToggleComponent>(item));
    }

    /// <summary>
    /// Switches weapons off and puts them away. Switched on, they are too big for a bag.
    /// </summary>
    public void Sheathe(EntityUid npc)
    {
        if (!IsBrawler(npc))
            return;

        foreach (var item in HeldGear(npc).ToArray())
        {
            if (TryComp<WieldableComponent>(item, out var wieldable) && wieldable.Wielded)
                _wieldable.TryUnwield(item, wieldable, npc);

            _toggle.TryDeactivate(item, npc, predicted: false);
            _inventory.TryStore(npc, item);
        }

        _debug.LogAction(npc, "brawler-sheathe");
    }

    private IEnumerable<EntityUid> HeldGear(EntityUid npc)
    {
        return _hands.EnumerateHeld(npc).Where(item => IsWeapon(item) || HasComp<BlockingComponent>(item));
    }

    private void Activate(EntityUid npc, EntityUid weapon)
    {
        if (TryComp<WieldableComponent>(weapon, out var wieldable))
        {
            if (!wieldable.Wielded)
                _wieldable.TryWield(weapon, wieldable, npc);

            return;
        }

        _toggle.TryActivate(weapon, npc, predicted: false);
    }

    private bool IsReady(EntityUid item)
    {
        if (TryComp<WieldableComponent>(item, out var wieldable) && !wieldable.Wielded)
            return false;

        return !HasComp<ItemToggleComponent>(item) || _toggle.IsActivated(item);
    }

    private bool IsWeapon(EntityUid item)
    {
        return HasComp<MeleeWeaponComponent>(item) && !HasComp<GunComponent>(item) && !HasComp<BlockingComponent>(item);
    }

    /// <summary>
    /// Weapons with a blade that switches on come first, then the one that hits harder.
    /// </summary>
    private bool TryFindWeapon(EntityUid npc, out EntityUid weapon)
    {
        weapon = _inventory.EnumerateCarried(npc)
            .Where(IsWeapon)
            .OrderByDescending(HasComp<ItemToggleMeleeWeaponComponent>)
            .ThenByDescending(item => Comp<MeleeWeaponComponent>(item).Damage.GetTotal().Float())
            .FirstOrDefault();
        return weapon.IsValid();
    }

    /// <summary>
    /// A shield for the other hand. There is none when the weapon takes both.
    /// </summary>
    private bool TryFindShield(EntityUid npc, out EntityUid shield)
    {
        shield = default;
        if (TryFindWeapon(npc, out var weapon) && HasComp<WieldableComponent>(weapon))
            return false;

        return _inventory.TryFind(npc, HasComp<BlockingComponent>, out shield);
    }

    /// <summary>
    /// A stimulant to take now: an enemy is in sight and the last dose has worn off.
    /// </summary>
    private bool TryFindStimulant(EntityUid npc, out EntityUid pen)
    {
        pen = default;
        if (!TryComp<BloodstreamComponent>(npc, out var blood) ||
            _solutions.TryGetSolution(npc, blood.BloodSolutionName, out _, out var inBlood) && inBlood.GetTotalPrototypeQuantity(Stimulant) > 0)
            return false;

        return _inventory.TryFind(npc, IsStimulant, out pen) && _aid.SeesEnemy(npc);
    }

    private bool IsStimulant(EntityUid item)
    {
        return TryComp<InjectorComponent>(item, out var injector) &&
               _solutions.TryGetSolution(item, injector.SolutionName, out _, out var dose) &&
               dose.GetTotalPrototypeQuantity(Stimulant) > 0;
    }
}
