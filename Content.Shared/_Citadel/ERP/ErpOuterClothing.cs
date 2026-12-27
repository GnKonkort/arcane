using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.ERP;

/// <summary>
/// Outer clothing checks for ERP access and breast motion.
/// Armor and hardsuits are recognized by the worn item's name, prototype, or hardsuit tag.
/// </summary>
public static class ErpOuterClothing
{
    private static readonly ProtoId<TagPrototype> HardsuitTag = "Hardsuit";

    private static readonly string[] ArmorOrHardsuitWords =
    [
        "armor",
        "armour",
        "armored",
        "armoured",
        "hardsuit",
        "carapace",
        "bulletproof",
        "скафандр",
        "броне",
        "брони",
        "броня",
        "панцир",
        "пуленепробив",
    ];

    private static readonly string[] HardsuitWords =
    [
        "hardsuit",
        "скафандр",
        "eva suit",
        "voidsuit",
        "exosuit",
    ];

    public static bool IsOuterClothing(EntityUid item, IEntityManager entities)
    {
        return entities.TryGetComponent(item, out ClothingComponent? clothing)
               && clothing.Slots.HasFlag(SlotFlags.OUTERCLOTHING);
    }

    /// <summary>
    /// Soft outerwear whose name is not armor or a hardsuit can stretch and bounce with the chest.
    /// </summary>
    public static bool AllowsBreastMotion(EntityUid item, IEntityManager entities, IPrototypeManager prototypes)
    {
        return IsOuterClothing(item, entities) && !MentionsArmorOrHardsuit(item, entities, prototypes);
    }

    /// <summary>
    /// Only a hardsuit or spacesuit in the outer slot blocks ERP access to the groin.
    /// </summary>
    public static bool BlocksGroinErp(EntityUid item, IEntityManager entities, IPrototypeManager prototypes, TagSystem tags)
    {
        if (!IsOuterClothing(item, entities))
            return false;

        if (tags.HasTag(item, HardsuitTag))
            return true;

        if (MentionsAny(item, entities, prototypes, HardsuitWords))
            return true;

        var proto = entities.GetComponent<MetaDataComponent>(item).EntityPrototype;
        return proto != null &&
               (IsPrototypeOrParent(proto, "ClothingOuterHardsuitBase", prototypes) ||
                IsPrototypeOrParent(proto, "ClothingOuterEVASuitBase", prototypes));
    }

    public static bool MentionsArmorOrHardsuit(EntityUid item, IEntityManager entities, IPrototypeManager prototypes)
    {
        if (entities.System<TagSystem>().HasTag(item, HardsuitTag))
            return true;

        return MentionsAny(item, entities, prototypes, ArmorOrHardsuitWords)
               || MentionsAny(item, entities, prototypes, HardsuitWords);
    }

    private static bool MentionsAny(
        EntityUid item,
        IEntityManager entities,
        IPrototypeManager prototypes,
        string[] words)
    {
        var meta = entities.GetComponent<MetaDataComponent>(item);
        if (ContainsAny(meta.EntityName, words))
            return true;

        var proto = meta.EntityPrototype;
        if (proto == null)
            return false;

        if (ContainsAny(proto.ID, words) || ContainsAny(proto.Name, words))
            return true;

        // Localized names live on the prototype id, so also read the English prototype name
        // already checked above and the current display name.
        return prototypes.TryIndex(proto.ID, out EntityPrototype? indexed)
               && (ContainsAny(indexed.Name, words) || ContainsAny(indexed.ID, words));
    }

    private static bool ContainsAny(string? text, string[] words)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        foreach (var word in words)
        {
            if (text.Contains(word, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsPrototypeOrParent(EntityPrototype proto, string id, IPrototypeManager prototypes)
    {
        if (proto.ID == id)
            return true;

        foreach (var parent in proto.Parents ?? [])
        {
            if (parent == id)
                return true;

            if (prototypes.TryIndex(parent, out EntityPrototype? parentProto) &&
                IsPrototypeOrParent(parentProto, id, prototypes))
            {
                return true;
            }
        }

        return false;
    }
}
