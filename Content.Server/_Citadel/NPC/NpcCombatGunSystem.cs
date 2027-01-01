using System.Linq;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Whitelist;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Gun handling for humanoid NPCs: in-hand cycling, wield prep, reload, and drawing a carried gun.
/// </summary>
public sealed partial class NpcCombatGunSystem : EntitySystem
{
    /// <summary>
    /// How far away loose ammo can lie and still be taken without walking to it.
    /// </summary>
    private const float ReloadReach = 2.8f;

    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly GunSystem _gun = default!;
    [Dependency] private readonly SharedWieldableSystem _wieldable = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;

    public void LogHtn(EntityUid npc, string action)
    {
        if (TryGetHeldGun(npc, out var gun))
            _debug.LogGun(npc, gun, action);
        else
            _debug.LogAction(npc, action);
    }

    /// <summary>
    /// The gun in the active hand. Shooting, wielding, and cycling all act on that hand only.
    /// </summary>
    public bool TryGetHeldGun(EntityUid npc, out EntityUid gun)
    {
        gun = default;
        if (!_gun.TryGetGun(npc, out var gunEnt))
            return false;

        gun = gunEnt.Owner;
        return gun == _hands.GetActiveItem(npc);
    }

    public bool CanFire(EntityUid gun)
    {
        if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
            return revolver.Chambers.All(x => x is null) || revolver.Chambers.Any(x => x is true);

        if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic) &&
            !HasMagazineProvider(gun))
        {
            return CanBallisticShoot(ballistic);
        }

        if (TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber))
        {
            if (chamber.BoltClosed is false)
                return false;

            // Chamber guns fire from the chamber. A loaded magazine with an empty chamber cannot shoot.
            return _gun.GetChamberEntity(gun) is { } ammo && IsAmmoValid(ammo);
        }

        if (HasMagazineProvider(gun))
            return CanMagazineShoot(gun);

        return true;
    }

    public bool NeedsCycle(EntityUid gun)
    {
        if (CanFire(gun))
            return false;

        if (TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber))
        {
            if (chamber.BoltClosed is false)
                return true;

            if (_gun.GetChamberEntity(gun) is { } chambered)
                return !IsAmmoValid(chambered) && MagazineHasAmmo(gun);

            return MagazineHasAmmo(gun);
        }

        if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic) &&
            !HasMagazineProvider(gun))
        {
            if (!ballistic.Cycleable || ballistic.Entities.Count == 0)
                return false;

            return !IsAmmoValid(ballistic.Entities[^1]);
        }

        return HasMagazineProvider(gun) && MagazineHasAmmo(gun) && !CanMagazineShoot(gun);
    }

    public bool NeedsReload(EntityUid gun)
    {
        return !HasUsableAmmo(gun) && !NeedsCycle(gun);
    }

    public bool HasUsableAmmo(EntityUid gun)
    {
        if (TryComp<ChamberMagazineAmmoProviderComponent>(gun, out _))
        {
            if (_gun.GetChamberEntity(gun) is { } chambered && IsAmmoValid(chambered))
                return true;

            return MagazineHasAmmo(gun);
        }

        // The ammo count of a revolver includes spent casings.
        if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
            return revolver.Chambers.Any(x => x is true);

        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref ammoEv);
        if (ammoEv.Count <= 0)
            return false;

        if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic) &&
            ballistic.Entities.Count > 0 &&
            !IsAmmoValid(ballistic.Entities[^1]) &&
            ballistic.Entities.Count + ballistic.UnspawnedCount <= 1)
            return false;

        return true;
    }

    public bool TryCycleHeldGun(EntityUid npc)
    {
        if (!TryGetHeldGun(npc, out var gun))
        {
            _debug.LogAction(npc, "cycle-skip", extra: "no held gun");
            return false;
        }

        _debug.LogGun(npc, gun, "cycle-begin");

        if (TryComp<WieldableComponent>(gun, out var wieldable) && !wieldable.Wielded)
        {
            _debug.LogGun(npc, gun, "cycle-skip", "not wielded");
            return false;
        }

        if (!NeedsCycle(gun))
        {
            var ready = CanFire(gun);
            _debug.LogGun(npc, gun, "cycle-skip", ready ? "already can fire" : "does not need cycle");
            return ready;
        }

        var looseBefore = _debug.CountLooseGuns(npc, gun);
        SetCombatMode(npc, false);

        // Chamber guns rack through the bolt itself. UseInHand also hits clothing, item slots,
        // and the magazine relay, which is the wrong action for a pistol cycle.
        if (TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber) && chamber.BoltClosed != null)
        {
            CycleChamberGun(npc, gun, chamber);
        }
        else
        {
            _debug.LogGun(npc, gun, "use-in-hand", "non-chamber cycle");
            if (!_hands.TryUseItemInHand(npc))
            {
                _debug.LogGun(npc, gun, "use-in-hand-failed");
                return false;
            }
        }

        _debug.WarnIfGunCopies(npc, gun, looseBefore);
        var readyAfter = CanFire(gun);
        _debug.LogGun(npc, gun, "cycle-end", readyAfter ? "can fire" : "still cannot fire");
        return readyAfter;
    }

    private void CycleChamberGun(EntityUid npc, EntityUid gun, ChamberMagazineAmmoProviderComponent chamber)
    {
        if (chamber.BoltClosed is false)
        {
            _slots.SetLock(gun, SharedGunSystem.ChamberSlot, false);
            _debug.LogGun(npc, gun, "bolt-close");
            _gun.SetBoltClosed(gun, chamber, true, npc);
            return;
        }

        _debug.LogGun(npc, gun, "bolt-open");
        _gun.SetBoltClosed(gun, chamber, false, npc);
        _slots.SetLock(gun, SharedGunSystem.ChamberSlot, false);
        _debug.LogGun(npc, gun, "bolt-close");
        _gun.SetBoltClosed(gun, chamber, true, npc);
    }

    private bool HasMagazineProvider(EntityUid gun)
    {
        return HasComp<ChamberMagazineAmmoProviderComponent>(gun) ||
               HasComp<MagazineAmmoProviderComponent>(gun);
    }

    public bool OffHandOccupied(EntityUid npc, EntityUid keep)
    {
        foreach (var held in _hands.EnumerateHeld(npc))
        {
            if (held == keep || HasComp<VirtualItemComponent>(held))
                continue;

            return true;
        }

        return false;
    }

    public bool TryPrepareWield(EntityUid npc)
    {
        if (!TryGetHeldGun(npc, out var gun))
        {
            _debug.LogAction(npc, "wield-prep-skip", extra: "no held gun");
            return false;
        }

        if (!TryComp<WieldableComponent>(gun, out var wieldable) || wieldable.Wielded)
        {
            _debug.LogGun(npc, gun, "wield-prep-skip", "already wielded or not wieldable");
            return true;
        }

        if (OffHandOccupied(npc, gun) && !_inventory.TryFreeHandsExcept(npc, gun))
        {
            _debug.LogGun(npc, gun, "wield-prep-failed", "off hand still occupied");
            return false;
        }

        var canWield = _wieldable.CanWield(gun, wieldable, npc, quiet: true);
        _debug.LogGun(npc, gun, "wield-prep", canWield ? "can wield" : "cannot wield");
        return canWield;
    }

    public bool CanReloadHeldGun(EntityUid npc)
    {
        return TryGetHeldGun(npc, out var gun) && TryFindReloadItem(npc, gun, out _);
    }

    /// <summary>
    /// Loads one magazine or one round into the held gun.
    /// </summary>
    public bool TryReloadHeldGun(EntityUid npc)
    {
        if (!TryGetHeldGun(npc, out var gun))
        {
            _debug.LogAction(npc, "reload-skip", extra: "no held gun");
            return false;
        }

        if (HasUsableAmmo(gun))
        {
            _debug.LogGun(npc, gun, "reload-skip", "already loaded");
            return true;
        }

        // Look first, so an NPC without ammo keeps its grip and its magazine.
        if (!TryFindReloadItem(npc, gun, out var item))
        {
            _debug.LogGun(npc, gun, "reload-skip", "no fitting ammo");
            return false;
        }

        _debug.LogGun(npc, gun, "reload-begin", $"item={item}");
        TryUnwield(npc, gun, "before reload");
        SetCombatMode(npc, false);

        if (!_inventory.TryFreeHandsExcept(npc, gun) || !TryClearSpent(npc, gun))
        {
            _debug.LogGun(npc, gun, "reload-failed", "could not free hands or empty the gun");
            return false;
        }

        if (_inventory.TryBringToHand(npc, item) && _hands.TrySelect(npc, item))
            _interaction.InteractUsing(npc, item, gun, Transform(gun).Coordinates, checkCanInteract: false, checkCanUse: false);

        _hands.TrySelect(npc, gun);

        if (NeedsCycle(gun))
            TryCycleHeldGun(npc);

        var loaded = HasUsableAmmo(gun);
        _debug.LogGun(npc, gun, "reload-end", loaded ? "loaded" : "failed");
        return loaded;
    }

    public bool CarriesUsableGun(EntityUid npc)
    {
        return TryFindCarriedGun(npc, out _);
    }

    /// <summary>
    /// Puts a carried loaded gun into the active hand. A gun already held in the other hand only needs the hand switched.
    /// </summary>
    public bool TryDrawCarriedGun(EntityUid npc)
    {
        if (!TryFindCarriedGun(npc, out var gun))
        {
            _debug.LogAction(npc, "draw-skip", extra: "no carried gun with ammo");
            return false;
        }

        _debug.LogGun(npc, gun, "draw-begin");

        if (TryGetHeldGun(npc, out var current) && current != gun)
            PutAwayGun(npc, current);

        var drawn = _inventory.TryBringToHand(npc, gun) && _hands.TrySelect(npc, gun);
        _debug.LogGun(npc, gun, "draw-end", drawn ? "in active hand" : "failed");
        return drawn;
    }

    public bool TryStowHeldGun(EntityUid npc)
    {
        if (!TryGetHeldGun(npc, out var gun))
        {
            _debug.LogAction(npc, "stow-gun-skip", extra: "no held gun");
            return false;
        }

        return PutAwayGun(npc, gun);
    }

    /// <summary>
    /// Stows a gun from the hands, or drops it when nothing has room for it.
    /// </summary>
    private bool PutAwayGun(EntityUid npc, EntityUid gun)
    {
        _debug.LogGun(npc, gun, "stow-gun-begin");
        TryUnwield(npc, gun, "before stow");

        if (_inventory.TryHolster(npc, gun))
        {
            _debug.LogGun(npc, gun, "stow-gun-end", "stowed");
            return true;
        }

        // Spent casings count as ammo when an NPC looks for a gun on the floor, so it would pick this one up again.
        if (!HasUsableAmmo(gun))
            EjectSpentCasings(npc, gun);

        _debug.LogGun(npc, gun, "stow-gun-end", "no room, dropping");
        return _hands.TryDrop(npc, gun, checkActionBlocker: false);
    }

    /// <summary>
    /// Takes the second hand off a wielded gun and returns the gun. Invalid when no gun is in the active hand.
    /// </summary>
    public EntityUid LowerHeldGun(EntityUid npc)
    {
        if (!TryGetHeldGun(npc, out var gun))
            return EntityUid.Invalid;

        TryUnwield(npc, gun, "lower");
        return gun;
    }

    private void TryUnwield(EntityUid npc, EntityUid gun, string reason)
    {
        if (!TryComp<WieldableComponent>(gun, out var wieldable) || !wieldable.Wielded)
            return;

        _debug.LogGun(npc, gun, "unwield", reason);
        _wieldable.TryUnwield(gun, wieldable, npc);
    }

    /// <summary>
    /// Makes room for fresh ammo: takes out an empty magazine or empties the cylinder.
    /// </summary>
    private bool TryClearSpent(EntityUid npc, EntityUid gun)
    {
        if (!HasMagazineProvider(gun))
        {
            if (HasComp<RevolverAmmoProviderComponent>(gun))
                EjectSpentCasings(npc, gun);

            return true;
        }

        if (!_slots.TryGetSlot(gun, SharedGunSystem.MagazineSlot, out var slot))
            return false;

        if (!slot.HasItem)
            return true;

        return _slots.TryEjectToHands(gun, slot, npc, excludeUserAudio: true, doAfter: false) &&
               _inventory.TryFreeHandsExcept(npc, gun);
    }

    private void EjectSpentCasings(EntityUid npc, EntityUid gun)
    {
        if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
            _gun.EmptyRevolver((gun, revolver), npc);
        else if (TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber) && chamber.BoltClosed is true)
            _gun.SetBoltClosed(gun, chamber, false, npc);
    }

    /// <summary>
    /// Prefers a loaded gun, then an empty one that carried ammo fits.
    /// </summary>
    private bool TryFindCarriedGun(EntityUid npc, out EntityUid gun)
    {
        if (_inventory.TryFind(npc, item => HasComp<GunComponent>(item) && HasUsableAmmo(item), out gun))
            return true;

        var active = _hands.GetActiveItem(npc);
        return _inventory.TryFind(npc,
            item => item != active &&
                    HasComp<GunComponent>(item) &&
                    _inventory.TryFind(npc, ammo => IsReloadItem(npc, item, ammo), out _),
            out gun);
    }

    private bool TryFindReloadItem(EntityUid npc, EntityUid gun, out EntityUid item)
    {
        return _inventory.TryFind(npc, carried => IsReloadItem(npc, gun, carried), out item) ||
               TryFindLooseReloadItem(npc, gun, ReloadReach, out item);
    }

    /// <summary>
    /// Finds the nearest ammo on the floor that fits the gun and has nothing in the way.
    /// </summary>
    public bool TryFindLooseReloadItem(EntityUid npc, EntityUid gun, float range, out EntityUid item)
    {
        if (HasMagazineProvider(gun))
            return TryFindLoose<BallisticAmmoProviderComponent>(npc, gun, range, out item);

        if (HasComp<BallisticAmmoProviderComponent>(gun) || HasComp<RevolverAmmoProviderComponent>(gun))
            return TryFindLoose<CartridgeAmmoComponent>(npc, gun, range, out item);

        item = default;
        return false;
    }

    private bool TryFindLoose<T>(EntityUid npc, EntityUid gun, float range, out EntityUid item) where T : IComponent
    {
        var fitting = _lookup.GetEntitiesInRange<T>(_transform.GetMapCoordinates(npc), range)
            .Select(ent => ent.Owner)
            .Where(ent => IsReloadItem(npc, gun, ent));
        return TryGetNearestReachable(npc, fitting, range, out item);
    }

    public bool TryGetNearestReachable(EntityUid npc, IEnumerable<EntityUid> items, float range, out EntityUid item)
    {
        var origin = _transform.GetMapCoordinates(npc).Position;
        var nearest = items
            .Where(ent => !_containers.IsEntityInContainer(ent))
            .OrderBy(ent => (_transform.GetMapCoordinates(ent).Position - origin).LengthSquared());
        foreach (var candidate in nearest)
        {
            if (!_interaction.InRangeUnobstructed(npc, candidate, range))
                continue;

            item = candidate;
            return true;
        }

        item = default;
        return false;
    }

    private bool IsReloadItem(EntityUid npc, EntityUid gun, EntityUid item)
    {
        if (HasMagazineProvider(gun))
            return IsUsableMagazine(npc, gun, item);

        if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic))
            return IsUsableAmmo(item, ballistic.Whitelist);

        return TryComp<RevolverAmmoProviderComponent>(gun, out var revolver) && IsUsableAmmo(item, revolver.Whitelist);
    }

    private bool IsUsableMagazine(EntityUid npc, EntityUid gun, EntityUid item)
    {
        if (!IsMagazineFor(npc, gun, item))
            return false;

        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(item, ref ammoEv);
        return ammoEv.Count > 0;
    }

    /// <summary>
    /// The item fits the magazine slot, loaded or not. A magazine already in the slot is no obstacle, it gets ejected first.
    /// </summary>
    private bool IsMagazineFor(EntityUid npc, EntityUid gun, EntityUid item)
    {
        return !HasComp<GunComponent>(item) &&
               HasComp<BallisticAmmoProviderComponent>(item) &&
               HasMagazineProvider(gun) &&
               _slots.TryGetSlot(gun, SharedGunSystem.MagazineSlot, out var slot) &&
               _slots.CanInsert(gun, item, npc, slot, swap: slot.HasItem);
    }

    private bool IsUsableAmmo(EntityUid item, EntityWhitelist? whitelist)
    {
        if (!TryComp<CartridgeAmmoComponent>(item, out var cartridge) || cartridge.Spent)
            return false;

        return whitelist != null && _whitelist.IsValid(whitelist, item);
    }

    private bool MagazineHasAmmo(EntityUid gun)
    {
        if (_gun.GetMagazineEntity(gun) is not { } mag)
            return false;

        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(mag, ref ammoEv);
        return ammoEv.Count > 0;
    }

    private bool CanMagazineShoot(EntityUid gun)
    {
        if (_gun.GetMagazineEntity(gun) is not { } mag)
            return true;

        return !TryComp<BallisticAmmoProviderComponent>(mag, out var ballistic) || CanBallisticShoot(ballistic);
    }

    private bool CanBallisticShoot(BallisticAmmoProviderComponent ballistic)
    {
        if (ballistic.Entities.Count == 0)
            return true;

        return IsAmmoValid(ballistic.Entities[^1]);
    }

    private bool IsAmmoValid(EntityUid ammo)
    {
        return !TryComp<CartridgeAmmoComponent>(ammo, out var cartridge) || !cartridge.Spent;
    }

    private void SetCombatMode(EntityUid npc, bool enabled)
    {
        if (TryComp<CombatModeComponent>(npc, out var combat))
            _combat.SetInCombatMode(npc, enabled, combat);
    }
}
