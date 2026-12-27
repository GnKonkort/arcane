using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared.Clothing.Components;
using Content.Shared.Foldable;
using Robust.Shared.GameObjects;

namespace Content.Shared._Arcane.ERP.Clothing;

/// <summary>
/// Helpers for jumpsuit breast coverage (pixel stretch on the client).
/// </summary>
public static class ErpJumpsuitDisplacement
{
    public const string Slot = "jumpsuit";
    public const string UndershirtSlot = "undershirt";

    public static bool TryGetBreastSize(ErpOrganVisualsComponent? visuals, out int size)
    {
        size = 0;
        if (visuals == null)
            return false;

        if (!visuals.Organs.TryGetValue(ErpOrganSlots.Breasts, out var cfg))
            return false;

        size = Math.Clamp(cfg.Size, 1, 4);
        return true;
    }

    /// <summary>
    /// Foldable uniforms can be pulled down to the waist. The folded sprite no longer covers the chest.
    /// The equipped prefix is checked as well as <see cref="FoldableComponent.IsFolded"/>,
    /// because clothing visuals can refresh before the fold state has synced.
    /// </summary>
    public static bool IsPulledToWaist(EntityUid uid, IEntityManager entities)
    {
        if (!entities.TryGetComponent(uid, out FoldableClothingComponent? foldable))
            return false;

        if (entities.TryGetComponent(uid, out FoldableComponent? fold) && fold.IsFolded)
            return true;

        // Prefix is applied in the same clothing update that swaps in the waist-down sprite.
        return !string.IsNullOrEmpty(foldable.FoldedEquippedPrefix) &&
               entities.TryGetComponent(uid, out ClothingComponent? clothing) &&
               clothing.EquippedPrefix == foldable.FoldedEquippedPrefix;
    }
}

/// <summary>
/// Raised after organ visuals were applied so clothing can refresh jumpsuit stretch.
/// </summary>
[ByRefEvent]
public readonly record struct ErpOrganVisualsUpdatedEvent;
