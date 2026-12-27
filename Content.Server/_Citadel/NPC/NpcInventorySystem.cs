using System.Linq;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;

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

    public bool TryHold(EntityUid npc, EntityUid item)
    {
        if (_hands.IsHolding(npc, item))
            return true;

        if (_hands.TryPickupAnyHand(npc, item, checkActionBlocker: false))
            return true;

        if (!TryFreeHand(npc))
            return false;

        return _hands.TryPickupAnyHand(npc, item, checkActionBlocker: false);
    }

    public bool TryStow(EntityUid npc, EntityUid item)
    {
        if (_hands.IsHolding(npc, item))
            _hands.TryDrop(npc, item, Transform(npc).Coordinates, checkActionBlocker: false);

        foreach (var slot in StowSlots)
        {
            if (!_inventory.TryGetSlotEntity(npc, slot, out var container))
                continue;

            if (!HasComp<StorageComponent>(container))
                continue;

            if (_storage.Insert(container.Value, item, out _, user: npc, playSound: false))
                return true;
        }

        foreach (var slot in PocketSlots)
        {
            if (_inventory.TryGetSlotEntity(npc, slot, out _))
                continue;

            if (_inventory.TryEquip(npc, item, slot, silent: true, force: true))
                return true;
        }

        TryHold(npc, item);
        return _hands.IsHolding(npc, item);
    }

    public void StowHeldItems(EntityUid npc)
    {
        foreach (var held in _hands.EnumerateHeld(npc).ToArray())
            TryStow(npc, held);
    }

    private bool TryFreeHand(EntityUid npc)
    {
        foreach (var held in _hands.EnumerateHeld(npc))
        {
            if (TryStow(npc, held) && !_hands.IsHolding(npc, held))
                return true;
        }

        return false;
    }
}
