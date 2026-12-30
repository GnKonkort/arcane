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
    [Dependency] private readonly SharedContainerSystem _containers = default!;

    private bool NeedsClothes(EntityUid uid)
    {
        return _worn.HasSlot(uid, "jumpsuit")
            && !_worn.TryGetSlotEntity(uid, "jumpsuit", out _)
            && !_worn.TryGetSlotEntity(uid, "outerClothing", out _);
    }

    public bool WantsClothes(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        // Clothes taken off for a wash are put back by the wash itself.
        if (TryComp<StationVisitorHygieneComponent>(uid, out var hygiene) && (hygiene.HeldClothes.Count > 0 || hygiene.InMachine.Count > 0))
            return false;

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
        }

        // Own clothes nearby are the Dress drive.
        if (social.StoredClothes.Count > 0)
            return false;

        if (needs.ClothesPassive && _timing.CurTime - needs.UndressedSince >= PassiveClothesTime)
            needs.ClothesPassive = false;

        return !needs.ClothesPassive || TryFindLooseClothes(uid, needs, Transform(uid), out _);
    }

    public bool FindClothes(EntityUid uid)
    {
        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return false;

        if (_inventory.TryFind(uid, item => TryClothesSlot(uid, item, out _), out var carried) && WearClothes(uid, carried))
            return true;

        var xform = Transform(uid);
        if (needs.ClothesItem is not { } loose || !IsLoose(loose))
        {
            needs.ClothesItem = null;
            if (TryFindLooseClothes(uid, needs, xform, out loose))
                needs.ClothesItem = loose;
        }

        if (needs.ClothesItem != null)
        {
            _visitors.SetMoveTarget(uid, loose);
            return true;
        }

        if (!TryPickClothesVendor(uid, needs, xform, out var machine))
        {
            needs.ClothesPassive = true;
            needs.UndressedSince = _timing.CurTime;
            return false;
        }

        needs.Machine = machine;
        needs.Vended = false;
        _visitors.SetMoveTarget(uid, machine);
        return true;
    }

    public VisitorStep ClothesStep(EntityUid uid)
    {
        if (!NeedsClothes(uid))
            return VisitorStep.Done;

        if (!TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            return VisitorStep.Failed;

        if (needs.ClothesItem is { } loose)
        {
            needs.ClothesItem = null;
            if (!IsLoose(loose) || !_transform.InRange(uid, loose, PickupReach) || !WearClothes(uid, loose))
                NoteFailed(uid, loose);
            return VisitorStep.Done;
        }

        if (needs.Machine is not { } machine)
            return VisitorStep.Failed;

        var step = Vend(uid, needs, machine, vend => TryChooseUniform(uid, machine, vend, out var id) ? id : null, out var bought);
        if (step == VisitorStep.Running)
            return step;

        if (bought != null)
            needs.ClothesItem = bought;
        else
            FailMachine(uid, needs, machine, TimeSpan.FromMinutes(2));
        return VisitorStep.Done;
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

    public bool IsLoose(EntityUid item)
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

    private bool TryPickClothesVendor(EntityUid uid, StationVisitorNeedsComponent needs, TransformComponent xform, out EntityUid machine)
    {
        machine = default;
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
