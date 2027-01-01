using System.Linq;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Item;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Lets NPCs take items into their hands and move them through bags, belts, and pockets.
/// </summary>
public sealed class NpcInventorySystem : EntitySystem
{
    private static readonly string[] StowSlots = ["belt", "back", "suitstorage"];
    private static readonly string[] PocketSlots = ["pocket1", "pocket2"];
    private static readonly string[] StoreSlots = ["back", "belt", "suitstorage"];

    // The back comes first; pockets follow, and the belt is the last place that is worn openly.
    private static readonly string[] BackSlots = ["suitstorage", "back"];

    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedItemSystem _items = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;

    public bool TryTakeFrom(EntityUid npc, EntityUid giver, EntityUid item)
    {
        if (_hands.IsHolding(giver, item))
        {
            if (!_hands.TryDrop(giver, item, Transform(npc).Coordinates, checkActionBlocker: false))
                return false;
        }
        else if (Transform(item).ParentUid != npc)
        {
            _transform.SetCoordinates(item, Transform(npc).Coordinates);
        }

        var taken = TryHold(npc, item) || TryStow(npc, item);
        _debug.LogAction(npc, "take-from", item, taken ? "ok" : "failed");
        return taken || Exists(item) && !_hands.IsHolding(giver, item);
    }

    public bool TryPickupLoose(EntityUid npc, EntityUid item)
    {
        if (!IsPortable(item) || _containers.IsEntityInContainer(item))
            return false;

        if (!_transform.InRange(npc, item, 2.8f))
            return false;

        var picked = TryHold(npc, item) || TryStow(npc, item);
        _debug.LogAction(npc, "pickup-loose", item, picked ? "ok" : "failed");
        return picked;
    }

    /// <summary>
    /// Leaves an item from the hands on the floor beside the NPC.
    /// </summary>
    public bool TryPutDown(EntityUid npc, EntityUid item)
    {
        var dropped = _hands.IsHolding(npc, item) && _hands.TryDrop(npc, item, Transform(npc).Coordinates, checkActionBlocker: false);
        _debug.LogAction(npc, "put-down", item, dropped ? "ok" : "failed");
        return dropped;
    }

    /// <summary>
    /// Pockets are filled by force, so furniture has to be refused here. A bookshelf in a pocket breaks the client.
    /// </summary>
    private bool IsPortable(EntityUid item)
    {
        return !TerminatingOrDeleted(item) && HasComp<ItemComponent>(item) && !Transform(item).Anchored;
    }

    public bool IsHolding(EntityUid npc, EntityUid item)
    {
        return _hands.IsHolding(npc, item);
    }

    public bool TryHold(EntityUid npc, EntityUid item)
    {
        if (_hands.IsHolding(npc, item))
            return true;

        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
        {
            _debug.LogAction(npc, "hold", item, "picked up");
            return true;
        }

        if (_hands.TryGetEmptyHand(npc, out _) || !TryFreeHand(npc))
        {
            _debug.LogAction(npc, "hold-failed", item, "no free hand");
            return false;
        }

        var held = _hands.TryPickupAnyHand(npc, item, checkActionBlocker: false);
        _debug.LogAction(npc, held ? "hold" : "hold-failed", item, held ? "picked up after free hand" : "pickup failed");
        return held;
    }

    /// <summary>
    /// Moves an item straight into a bag or pocket. An item that fits nowhere stays where it is.
    /// </summary>
    public bool TryStow(EntityUid npc, EntityUid item)
    {
        if (!IsPortable(item))
            return false;

        foreach (var slot in StowSlots)
        {
            if (!_inventory.TryGetSlotEntity(npc, slot, out var container))
                continue;

            if (!TryComp<StorageComponent>(container, out var storage))
                continue;

            if (storage.Container.Contains(item))
                return true;

            if (_storage.Insert(container.Value, item, out _, user: npc, storageComp: storage, playSound: false))
            {
                _debug.LogAction(npc, "stow", item, $"slot={slot}");
                return true;
            }
        }

        foreach (var slot in PocketSlots)
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out var pocket))
            {
                if (pocket == item)
                    return true;
                continue;
            }

            if (_inventory.TryEquip(npc, item, slot, silent: true, force: true))
            {
                _debug.LogAction(npc, "stow", item, $"slot={slot}");
                return true;
            }
        }

        if (_hands.IsHolding(npc, item))
            return true;

        return !_containers.IsEntityInContainer(item) && TryHold(npc, item);
    }

    /// <summary>
    /// Puts an item into a bag, then a fitting pocket, then a free hand.
    /// Leaves it on the floor only when none of those has room.
    /// </summary>
    public bool TryCarry(EntityUid npc, EntityUid item)
    {
        if (!IsPortable(item))
            return false;

        if (IsWornOrCarried(npc, item) || TryStore(npc, item))
            return true;

        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
            return true;

        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
        {
            if (TryStore(npc, held) && _hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when a bag or a pocket has room for the item. Distance to the item does not matter.
    /// </summary>
    public bool CanStore(EntityUid npc, EntityUid item)
    {
        return CanPocket(npc, item) || CanBag(npc, item);
    }

    private bool CanBag(EntityUid npc, EntityUid item)
    {
        foreach (var slot in StoreSlots)
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out var container)
                && container != item
                && TryComp<StorageComponent>(container, out var storage)
                && _storage.CanInsert(container.Value, item, out _, storage, ignoreStacks: true))
                return true;
        }

        return false;
    }

    private bool CanPocket(EntityUid npc, EntityUid item)
    {
        return TryComp<ItemComponent>(item, out var itemComp)
            && _items.GetSizePrototype(itemComp.Size) <= _items.GetSizePrototype(InventorySystem.PocketableItemSize)
            && PocketSlots.Any(slot => IsFreeSlot(npc, slot));
    }

    private bool TryPocket(EntityUid npc, EntityUid item)
    {
        if (!CanPocket(npc, item))
            return false;

        // The size and the slot are checked above. Forcing skips the reach check, the caller has already made it.
        return PocketSlots.Any(slot => IsFreeSlot(npc, slot) && _inventory.TryEquip(npc, item, slot, silent: true, force: true));
    }

    private bool IsFreeSlot(EntityUid npc, string slot)
    {
        return _inventory.TryGetSlot(npc, slot, out var definition)
            && (definition.DependsOn == null || _inventory.TryGetSlotEntity(npc, definition.DependsOn, out _))
            && !_inventory.TryGetSlotEntity(npc, slot, out _);
    }

    private bool CanWear(EntityUid npc, EntityUid item, string slot)
    {
        return IsFreeSlot(npc, slot) && _inventory.CanEquip(npc, item, slot, out _);
    }

    public bool CanHolster(EntityUid npc, EntityUid item)
    {
        return _hands.IsHolding(npc, item, out var hand)
            && _hands.CanDropHeld(npc, hand, checkActionBlocker: false)
            && (BackSlots.Any(slot => CanWear(npc, item, slot)) || CanWear(npc, item, "belt") || CanStore(npc, item));
    }

    /// <summary>
    /// Moves a held item onto the back, then into a pocket, onto the belt, or into a bag.
    /// </summary>
    public bool TryHolster(EntityUid npc, EntityUid item)
    {
        if (!CanHolster(npc, item))
            return false;

        return BackSlots.Any(slot => TryWear(npc, item, slot))
            || TryPocket(npc, item)
            || TryWear(npc, item, "belt")
            || TryStore(npc, item);
    }

    private bool TryWear(EntityUid npc, EntityUid item, string slot)
    {
        return CanWear(npc, item, slot) && _inventory.TryEquip(npc, item, slot, silent: true);
    }

    /// <summary>
    /// Puts an item into a bag or a fitting pocket, never into a hand.
    /// </summary>
    public bool TryStore(EntityUid npc, EntityUid item)
    {
        foreach (var slot in StoreSlots)
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out var container)
                && TryComp<StorageComponent>(container, out var storage)
                && _storage.CanInsert(container.Value, item, out _, storage, ignoreStacks: true)
                && _storage.Insert(container.Value, item, out _, user: npc, storageComp: storage, playSound: false, stackAutomatically: false))
                return true;
        }

        return TryPocket(npc, item);
    }

    /// <summary>
    /// Takes an item out of a hand, a slot, or a bag, whoever it belongs to. The caller moves it on at once.
    /// </summary>
    public void Free(EntityUid item)
    {
        if (_containers.TryGetContainingContainer(item, out var container))
            _containers.Remove(item, container, force: true);
    }

    public bool IsWornOrCarried(EntityUid npc, EntityUid item)
    {
        var current = Transform(item).ParentUid;
        for (var i = 0; i < 6 && current.IsValid(); i++)
        {
            if (current == npc)
                return true;
            current = Transform(current).ParentUid;
        }

        return false;
    }

    public bool TryBringToHand(EntityUid npc, EntityUid item)
    {
        if (_hands.IsHolding(npc, item))
        {
            _debug.LogAction(npc, "draw-from-inventory", item, "already held");
            return true;
        }

        _debug.LogAction(npc, "draw-from-inventory-begin", item);

        if (!_hands.TryGetEmptyHand(npc, out _) && !TryFreeHand(npc))
        {
            _debug.LogAction(npc, "draw-from-inventory-failed", item, "no free hand");
            return false;
        }

        if (!_containers.TryGetContainingContainer(item, out var container))
        {
            var heldLoose = TryHold(npc, item);
            _debug.LogAction(npc, heldLoose ? "draw-from-inventory" : "draw-from-inventory-failed", item, "loose");
            return heldLoose;
        }

        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
        {
            _debug.LogAction(npc, "draw-from-inventory", item, "from container");
            return true;
        }

        _containers.Remove(item, container, force: true);
        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
        {
            _debug.LogAction(npc, "draw-from-inventory", item, "force removed then held");
            return true;
        }

        _containers.Insert(item, container, force: true);
        _debug.LogAction(npc, "draw-from-inventory-failed", item, "returned to container");
        return false;
    }

    public bool TryFind(EntityUid npc, Func<EntityUid, bool> predicate, out EntityUid item)
    {
        foreach (var carried in EnumerateCarried(npc))
        {
            if (!predicate(carried))
                continue;

            item = carried;
            return true;
        }

        item = default;
        return false;
    }

    public IEnumerable<EntityUid> EnumerateCarried(EntityUid npc)
    {
        foreach (var held in _hands.EnumerateHeld(npc))
            yield return held;

        foreach (var slot in PocketSlots)
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out var pocket))
                yield return pocket.Value;
        }

        foreach (var slot in StowSlots)
        {
            if (!_inventory.TryGetSlotEntity(npc, slot, out var container))
                continue;

            // A gun or another single item can hang in the slot itself.
            if (!TryComp<StorageComponent>(container, out var storage))
            {
                yield return container.Value;
                continue;
            }

            foreach (var stored in storage.Container.ContainedEntities)
                yield return stored;
        }
    }

    public bool HasFreeCarry(EntityUid npc)
    {
        if (_hands.TryGetEmptyHand(npc, out _))
            return true;

        foreach (var slot in PocketSlots)
        {
            if (_inventory.HasSlot(npc, slot) && !_inventory.TryGetSlotEntity(npc, slot, out _))
                return true;
        }

        foreach (var slot in StowSlots)
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out var container) && HasComp<StorageComponent>(container))
                return true;
        }

        return false;
    }

    public void StowHeldItems(EntityUid npc)
    {
        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
            TryStow(npc, held);
    }

    /// <summary>
    /// Frees every hand except the one holding <paramref name="keep"/>.
    /// Prefers pockets, belt, and bag; drops only when nothing can store the item.
    /// </summary>
    public bool TryFreeHandsExcept(EntityUid npc, EntityUid keep)
    {
        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
        {
            if (held == keep || HasComp<VirtualItemComponent>(held))
                continue;

            if (TryStow(npc, held) && !_hands.IsHolding(npc, held))
                continue;

            _debug.LogAction(npc, "free-hands-drop", held);
            _hands.TryDrop(npc, held, checkActionBlocker: false);
        }

        return _hands.TryGetEmptyHand(npc, out _);
    }

    public bool TryFreeHand(EntityUid npc)
    {
        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
        {
            if (TryStow(npc, held) && !_hands.IsHolding(npc, held))
                return true;
        }

        return false;
    }
}
