using Content.Shared.Clothing.Components;
using Content.Shared.Foldable;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;

namespace Content.Shared._Arcane.ERP.Clothing;

/// <summary>
/// A foldable uniform pulled down to the waist stops hiding the chest.
/// The groin stays hidden because the legs remain covered.
/// </summary>
public sealed class ErpFoldedUniformSystem : EntitySystem
{
    [Dependency] private readonly SharedHumanoidAppearanceSystem _humanoid = default!;

    /// <summary>
    /// Called from the existing fold handler. A second subscription to
    /// <see cref="FoldedEvent"/> on the same component crashes startup.
    /// </summary>
    public void HandleFolded(EntityUid uid, bool folded)
    {
        if (!TryComp<ClothingComponent>(uid, out var clothing) ||
            clothing.InSlotFlag != SlotFlags.INNERCLOTHING)
        {
            return;
        }

        var wearer = Transform(uid).ParentUid;
        if (!TryComp<HumanoidAppearanceComponent>(wearer, out var humanoid))
            return;

        var dirty = false;
        _humanoid.SetLayerVisibility(
            (wearer, humanoid),
            HumanoidVisualLayers.ErpChest,
            visible: folded,
            SlotFlags.INNERCLOTHING,
            ref dirty);

        if (dirty)
            Dirty(wearer, humanoid);

        var ev = new ErpUniformFoldedEvent(uid, folded);
        RaiseLocalEvent(wearer, ref ev);
    }
}

/// <summary>
/// Raised on the wearer after a uniform is folded or unfolded.
/// </summary>
[ByRefEvent]
public readonly record struct ErpUniformFoldedEvent(EntityUid Clothing, bool Folded);
