using Content.Server.NPC.HTN;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Clothing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.VendingMachines;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorNeedsSystem
{
    private const float ClothesSightRange = 7f;
    private static readonly TimeSpan PassiveClothesTime = TimeSpan.FromSeconds(30);

    [Dependency] private readonly InventorySystem _worn = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;

    private bool NeedsClothes(EntityUid uid)
    {
        return _worn.HasSlot(uid, "jumpsuit")
            && !_worn.TryGetSlotEntity(uid, "jumpsuit", out _)
            && !_worn.TryGetSlotEntity(uid, "outerClothing", out _);
    }

    private bool TryClothes(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!NeedsClothes(uid))
        {
            needs.UndressedSince = TimeSpan.Zero;
            needs.ClothesPassive = false;
            return false;
        }

        if (needs.UndressedSince == TimeSpan.Zero)
        {
            needs.UndressedSince = _timing.CurTime;
            needs.ClothesPassive = _random.Prob(0.4f);
            needs.NextClothesSearch = TimeSpan.Zero;
        }

        if (needs.ClothesPassive && _timing.CurTime - needs.UndressedSince >= PassiveClothesTime)
        {
            needs.ClothesPassive = false;
            needs.NextClothesSearch = TimeSpan.Zero;
        }

        if (social.StoredClothes.Count > 0)
            return false;

        if (_inventory.TryFind(uid, item => TryClothesSlot(uid, item, out _), out var carried) && WearClothes(uid, carried))
        {
            FinishClothes(uid, visitor, needs, social);
            return true;
        }

        if (TryFindLooseClothes(uid, needs, xform, out var loose))
        {
            ClearTrip(uid, visitor, social);
            StandVisitor(uid, visitor);
            needs.Choice = StationVisitorChoice.Clothes;
            needs.Seeking = true;
            needs.ClothesItem = loose;
            needs.ClothesTripUntil = _timing.CurTime + TimeSpan.FromSeconds(20);
            visitor.TravelTarget = Transform(loose).Coordinates;
            WriteNeedTarget(uid, visitor.TravelTarget.Value);
            _visitors.SyncVisitor(uid);
            return ContinueClothes(uid, visitor, needs, social, xform);
        }

        if (needs.ClothesPassive || _timing.CurTime < needs.NextClothesSearch)
            return false;

        needs.NextClothesSearch = _timing.CurTime + TimeSpan.FromSeconds(15);
        if (!TryPickClothesVendor(uid, needs, xform, out var machine, out var itemId))
        {
            needs.ClothesPassive = true;
            needs.UndressedSince = _timing.CurTime;
            return false;
        }

        ClearTrip(uid, visitor, social);
        StandVisitor(uid, visitor);
        needs.Choice = StationVisitorChoice.Clothes;
        needs.Seeking = true;
        needs.Machine = machine;
        needs.WantedItem = itemId;
        needs.Vended = false;
        xform.Coordinates.TryDistance(EntityManager, Transform(machine).Coordinates, out var distance);
        needs.ClothesTripUntil = _timing.CurTime + TimeSpan.FromSeconds(40f + distance);
        visitor.TravelTarget = Transform(machine).Coordinates;
        WriteNeedTarget(uid, visitor.TravelTarget.Value);
        Log.Info($"visitor {ToPrettyString(uid)} walking to clothing vendor {ToPrettyString(machine)}");
        _visitors.SyncVisitor(uid);
        return true;
    }

    private bool ContinueClothes(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!NeedsClothes(uid))
        {
            FinishClothes(uid, visitor, needs, social);
            return false;
        }

        needs.Seeking = true;
        if (!needs.Vended && needs.ClothesItem == null && _timing.CurTime >= needs.NextClothesSearch)
        {
            needs.NextClothesSearch = _timing.CurTime + TimeSpan.FromSeconds(2);
            if (TryFindLooseClothes(uid, needs, xform, out var nearby))
            {
                needs.ClothesItem = nearby;
                needs.Machine = null;
                needs.ClothesTripUntil = _timing.CurTime + TimeSpan.FromSeconds(20);
                visitor.TravelTarget = Transform(nearby).Coordinates;
                WriteNeedTarget(uid, visitor.TravelTarget.Value);
            }
        }

        if (needs.ClothesItem is { } loose)
        {
            if (!IsLoose(loose) || _timing.CurTime >= needs.ClothesTripUntil)
            {
                needs.FailedMachines[loose] = _timing.CurTime + TimeSpan.FromSeconds(60);
                ClearTrip(uid, visitor, social);
                needs.NextChoice = _timing.CurTime;
                return false;
            }

            if (!_transform.InRange(uid, loose, 1.5f))
            {
                WalkToClothes(uid, visitor, Transform(loose).Coordinates);
                return true;
            }

            if (!WearClothes(uid, loose))
            {
                needs.FailedMachines[loose] = _timing.CurTime + TimeSpan.FromSeconds(60);
                ClearTrip(uid, visitor, social);
                return false;
            }

            FinishClothes(uid, visitor, needs, social);
            return true;
        }

        if (needs.Machine is not { } machine || !Exists(machine) || !TryComp<VendingMachineComponent>(machine, out var vend))
        {
            ClearTrip(uid, visitor, social);
            return false;
        }

        if (needs.Vended)
        {
            if (needs.WantedItem != null && TryFindLoose(machine, needs.WantedItem, out var bought))
            {
                if (_transform.InRange(uid, bought, 2.8f))
                {
                    _inventory.TryPickupLoose(uid, bought);
                    if (WearClothes(uid, bought))
                    {
                        FinishClothes(uid, visitor, needs, social);
                        return true;
                    }
                }

                if (_timing.CurTime > needs.WaitUntil)
                    return FailClothes(uid, visitor, needs, social, machine, "empty");

                visitor.TravelTarget = Transform(bought).Coordinates;
                WriteNeedTarget(uid, visitor.TravelTarget.Value);
                _visitors.SyncVisitor(uid);
                return true;
            }

            if (_timing.CurTime > needs.WaitUntil)
                return FailClothes(uid, visitor, needs, social, machine, "empty");

            visitor.TravelTarget = null;
            _visitors.SyncVisitor(uid);
            return true;
        }

        if (_timing.CurTime >= needs.ClothesTripUntil)
            return FailClothes(uid, visitor, needs, social, machine, "blocked");

        if (!_transform.InRange(uid, machine, 2.8f))
        {
            WalkToClothes(uid, visitor, Transform(machine).Coordinates);
            return true;
        }

        visitor.TravelTarget = null;
        _visitors.SyncVisitor(uid);
        if (!_power.IsPowered(machine) || vend.Broken)
            return FailClothes(uid, visitor, needs, social, machine, "off");

        if (!_access.IsAllowed(uid, machine))
            return FailClothes(uid, visitor, needs, social, machine, "denied");

        if (vend.Ejecting || vend.Denying)
            return true;

        if (!TryChooseUniform(uid, machine, vend, out var itemId))
            return FailClothes(uid, visitor, needs, social, machine, "empty");

        needs.WantedItem = itemId;
        needs.Vended = true;
        needs.WaitUntil = _timing.CurTime + vend.EjectDelay + TimeSpan.FromSeconds(8);
        _vending.AuthorizedVend(machine, uid, InventoryType.Regular, itemId, vend);
        Log.Info($"visitor {ToPrettyString(uid)} bought {itemId} from {ToPrettyString(machine)} credits={needs.Credits}");
        return true;
    }

    private void WalkToClothes(EntityUid uid, StationVisitorComponent visitor, EntityCoordinates goal)
    {
        KeepTravel(uid, visitor, goal);
        WriteNeedTarget(uid, goal);
        if (visitor.SyncedTravel is { } synced
            && !_transform.InRange(Transform(uid).Coordinates, synced, 1.3f)
            && TryComp<HTNComponent>(uid, out var htn)
            && !htn.Blackboard.TryGetValue<EntityCoordinates>("VisitorMoveTarget", out _, EntityManager))
        {
            htn.Blackboard.SetValue("VisitorMoveTarget", synced);
            _htn.Replan(htn);
        }

        _visitors.SyncVisitor(uid);
    }

    private bool FailClothes(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social, EntityUid machine, string reason)
    {
        FailMachine(uid, visitor, needs, social, machine, reason);
        needs.FailedMachines[machine] = _timing.CurTime + TimeSpan.FromMinutes(2);
        needs.NextClothesSearch = _timing.CurTime + TimeSpan.FromSeconds(4);
        return false;
    }

    private void FinishClothes(EntityUid uid, StationVisitorComponent visitor, StationVisitorNeedsComponent needs, StationVisitorSocialComponent social)
    {
        if (needs.Choice == StationVisitorChoice.Clothes)
            ClearTrip(uid, visitor, social);

        needs.UndressedSince = TimeSpan.Zero;
        needs.ClothesPassive = false;
        needs.NextClothesSearch = TimeSpan.Zero;
        _visitors.SyncVisitor(uid);
    }

    private bool WearClothes(EntityUid uid, EntityUid item)
    {
        if (!TryClothesSlot(uid, item, out var slot))
            return false;

        if (!IsLoose(item) && !_inventory.IsWornOrCarried(uid, item))
            return false;

        if (IsLoose(item))
            _inventory.TryPickupLoose(uid, item);

        if (_worn.CanEquip(uid, item, slot, out var reason))
            return _worn.TryEquip(uid, item, slot, silent: true);

        // A full inventory leaves the uniform on the floor just past reach.
        return reason == "interaction-system-user-interaction-cannot-reach"
            && _transform.InRange(uid, item, 2.8f)
            && _worn.TryEquip(uid, item, slot, silent: true, force: true);
    }

    private bool IsLoose(EntityUid item)
    {
        if (TerminatingOrDeleted(item) || _containers.IsEntityOrParentInContainer(item))
            return false;

        var xform = Transform(item);
        return !xform.Anchored && (xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid);
    }

    private bool TryClothesSlot(EntityUid uid, EntityUid item, out string slot)
    {
        slot = string.Empty;
        if (!TryComp<ClothingComponent>(item, out var clothing))
            return false;

        var id = MetaData(item).EntityPrototype?.ID ?? string.Empty;
        if (!SuitsSpecies(uid, id))
            return false;

        if ((clothing.Slots & SlotFlags.INNERCLOTHING) != 0 && _worn.HasSlot(uid, "jumpsuit"))
            slot = "jumpsuit";
        else if ((clothing.Slots & SlotFlags.OUTERCLOTHING) != 0 && _worn.HasSlot(uid, "outerClothing"))
            slot = "outerClothing";
        else
            return false;

        return !_worn.TryGetSlotEntity(uid, slot, out _);
    }

    private bool SuitsSpecies(EntityUid uid, string id)
    {
        var enviro = id.Contains("Enviro", StringComparison.OrdinalIgnoreCase);
        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.Species == "Plasmaman")
            return enviro;

        return !enviro;
    }

    private bool TryFindLooseClothes(EntityUid uid, StationVisitorNeedsComponent needs, TransformComponent xform, out EntityUid item)
    {
        item = default;
        var best = float.MaxValue;
        var found = false;
        foreach (var clothes in _lookup.GetEntitiesInRange<ClothingComponent>(xform.Coordinates, ClothesSightRange, LookupFlags.Uncontained))
        {
            var candidate = clothes.Owner;
            if (!IsLoose(candidate) || IsFailed(needs, candidate) || !TryClothesSlot(uid, candidate, out var slot))
                continue;

            if (HasComp<StationVisitorLaundryComponent>(candidate) || IsClaimedClothes(uid, candidate))
                continue;

            if (!_examine.InRangeUnOccluded(uid, candidate, ClothesSightRange))
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, Transform(candidate).Coordinates, out var dist))
                continue;

            if (slot == "outerClothing")
                dist += 4f;

            if (dist >= best)
                continue;

            best = dist;
            item = candidate;
            found = true;
        }

        return found;
    }

    private bool IsClaimedClothes(EntityUid uid, EntityUid item)
    {
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorSocialComponent>(Transform(item).Coordinates, 20f))
        {
            if (other.Owner != uid && other.Comp.StoredClothes.Contains(item))
                return true;
        }

        return false;
    }

    private bool TryPickClothesVendor(EntityUid uid, StationVisitorNeedsComponent needs, TransformComponent xform, out EntityUid machine, out string itemId)
    {
        machine = default;
        itemId = string.Empty;
        var station = _stations.GetOwningStation(uid, xform);
        var best = float.MaxValue;
        var found = false;
        var query = EntityQueryEnumerator<VendingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var vendUid, out var vend, out var vendXform))
        {
            if (vendXform.MapID != xform.MapID || vendXform.GridUid != xform.GridUid || vend.Broken || IsFailed(needs, vendUid))
                continue;

            if (station != null && _stations.GetOwningStation(vendUid, vendXform) != station)
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, vendXform.Coordinates, out var dist) || dist >= best)
                continue;

            if (!_power.IsPowered(vendUid) || !_access.IsAllowed(uid, vendUid))
                continue;

            if (!TryChooseUniform(uid, vendUid, vend, out var chosen))
                continue;

            // The general clothing vendor wins over a closer costume machine.
            if (!IsJumpsuit(chosen))
                dist += 2000f;
            else if (MetaData(vendUid).EntityPrototype?.ID != "VendingMachineClothing")
                dist += 1000f;

            if (dist >= best)
                continue;

            best = dist;
            machine = vendUid;
            itemId = chosen;
            found = true;
        }

        return found;
    }

    private bool TryChooseUniform(EntityUid uid, EntityUid machine, VendingMachineComponent vend, out string itemId)
    {
        itemId = string.Empty;
        var jumpsuits = new List<string>();
        var uniforms = new List<string>();
        foreach (var entry in _vending.GetAvailableInventory(machine, vend))
        {
            if (entry.Type != InventoryType.Regular || entry.Amount <= 0)
                continue;

            if (!_proto.TryIndex<EntityPrototype>(entry.ID, out var proto) || proto.Abstract)
                continue;

            if (!proto.TryComp(out ClothingComponent? clothing, _factory) || (clothing.Slots & SlotFlags.INNERCLOTHING) == 0)
                continue;

            if (!SuitsSpecies(uid, proto.ID))
                continue;

            uniforms.Add(proto.ID);
            if (IsJumpsuit(proto.ID))
                jumpsuits.Add(proto.ID);
        }

        var choices = jumpsuits.Count > 0 ? jumpsuits : uniforms;
        if (choices.Count == 0)
            return false;

        itemId = _random.Pick(choices);
        return true;
    }

    private static bool IsJumpsuit(string id)
    {
        return id.StartsWith("ClothingUniformJumpsuit", StringComparison.Ordinal)
            || id.StartsWith("ClothingUniformEnvirosuit", StringComparison.Ordinal);
    }
}
