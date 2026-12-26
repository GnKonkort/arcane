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

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FoldableClothingComponent, FoldedEvent>(OnFolded);
    }

    private void OnFolded(Entity<FoldableClothingComponent> ent, ref FoldedEvent args)
    {
        if (!TryComp<ClothingComponent>(ent, out var clothing) ||
            clothing.InSlotFlag != SlotFlags.INNERCLOTHING)
        {
            return;
        }

        var wearer = Transform(ent).ParentUid;
        if (!TryComp<HumanoidAppearanceComponent>(wearer, out var humanoid))
            return;

        var dirty = false;
        _humanoid.SetLayerVisibility(
            (wearer, humanoid),
            HumanoidVisualLayers.ErpChest,
            visible: args.IsFolded,
            SlotFlags.INNERCLOTHING,
            ref dirty);

        if (dirty)
            Dirty(wearer, humanoid);
    }
}
