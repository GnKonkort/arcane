using System.Linq;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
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

    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;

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

        if (TryHold(npc, item) || TryStow(npc, item))
            return true;

        return Exists(item) && !_hands.IsHolding(giver, item);
    }

    public bool TryPickupLoose(EntityUid npc, EntityUid item)
    {
        if (!Exists(item) || _containers.IsEntityInContainer(item))
            return false;

        if (!_transform.InRange(npc, item, 2.8f))
            return false;

        return TryHold(npc, item) || TryStow(npc, item);
    }

    /// <summary>
    /// Leaves an item from the hands on the floor beside the NPC.
    /// </summary>
    public bool TryPutDown(EntityUid npc, EntityUid item)
    {
        return _hands.IsHolding(npc, item) && _hands.TryDrop(npc, item, Transform(npc).Coordinates, checkActionBlocker: false);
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
            return true;

        if (_hands.TryGetEmptyHand(npc, out _) || !TryFreeHand(npc))
            return false;

        return _hands.TryPickupAnyHand(npc, item, checkActionBlocker: false);
    }

    /// <summary>
    /// Moves an item straight into a bag or pocket. An item that fits nowhere stays where it is.
    /// </summary>
    public bool TryStow(EntityUid npc, EntityUid item)
    {
        if (TerminatingOrDeleted(item))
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
                return true;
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
                return true;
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
        if (TerminatingOrDeleted(item))
            return false;

        if (IsWornOrCarried(npc, item) || TryStoreOnly(npc, item))
            return true;

        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
            return true;

        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
        {
            if (TryStoreOnly(npc, held) && _hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
                return true;
        }

        return false;
    }

    private bool TryStoreOnly(EntityUid npc, EntityUid item)
    {
        foreach (var slot in new[] { "back", "belt", "suitstorage" })
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out var container)
                && TryComp<StorageComponent>(container, out var storage)
                && _storage.CanInsert(container.Value, item, out _, storage, ignoreStacks: true)
                && _storage.Insert(container.Value, item, out _, user: npc, storageComp: storage, playSound: false, stackAutomatically: false))
                return true;
        }

        foreach (var slot in PocketSlots)
        {
            if (!_inventory.TryGetSlotEntity(npc, slot, out _) && _inventory.TryEquip(npc, item, slot, silent: true))
                return true;
        }

        return false;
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
            return true;

        if (!_hands.TryGetEmptyHand(npc, out _) && !TryFreeHand(npc))
            return false;

        if (!_containers.TryGetContainingContainer(item, out var container))
            return TryHold(npc, item);

        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
            return true;

        _containers.Remove(item, container, force: true);
        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
            return true;

        _containers.Insert(item, container, force: true);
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
            if (!_inventory.TryGetSlotEntity(npc, slot, out var container)
                || !TryComp<StorageComponent>(container, out var storage))
                continue;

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

    private bool TryFreeHand(EntityUid npc)
    {
        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
        {
            if (TryStow(npc, held) && !_hands.IsHolding(npc, held))
                return true;
        }

        return false;
    }
}
