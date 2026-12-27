using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.TentacleKudzu;
using Content.Shared.Inventory;
using Robust.Shared.Serialization;
using Content.Shared._Arcane.Body.Part;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;
using Content.Shared._Arcane.Silicons;
using Content.Shared.Clothing.Components;
using Robust.Shared.IoC;

namespace Content.Shared._Arcane.ErpPanel.Requirements;

[Serializable, NetSerializable]
public sealed partial class ExposedBodyPartRequirement : InvertableErpRequirement
{
    private static readonly ProtoId<TagPrototype> SkirtTag = "Skirt";

    [DataField(required: true)]
    public ErpBodyPartType Part;

    public override bool IsAvailable(EntityUid uid, IEntityManager entityManager)
    {
        // Если на борге есть компонент прикрытия, считаем что часть тела не открыта
        if (entityManager.HasComponent<SiliconModestyComponent>(uid))
            return Inverted;

        var coveringSlots = Part switch
        {
            ErpBodyPartType.Chest => SlotFlags.INNERCLOTHING | SlotFlags.OUTERCLOTHING | SlotFlags.UNDERSHIRT,
            ErpBodyPartType.Groin => SlotFlags.INNERCLOTHING | SlotFlags.OUTERCLOTHING | SlotFlags.UNDERWEAR | SlotFlags.GROIN, // модифицированно Citadel
            ErpBodyPartType.Butt => SlotFlags.INNERCLOTHING | SlotFlags.OUTERCLOTHING | SlotFlags.UNDERWEAR | SlotFlags.PLUG,

            _ => SlotFlags.NONE,
        };

        if (coveringSlots == SlotFlags.NONE)
            return false;

        var inventory = entityManager.System<InventorySystem>();
        if (!inventory.TryGetContainerSlotEnumerator(uid, out var slots, coveringSlots))
            return false;

        var isExposed = true;
        var tag = entityManager.System<TagSystem>();

        while (slots.MoveNext(out var containerSlot))
        {
            if (containerSlot?.ContainedEntity is not { } item)
                continue;

            if (Part is ErpBodyPartType.Groin or ErpBodyPartType.Butt
                && entityManager.TryGetComponent<TagComponent>(item, out var tagComp)
                && tag.HasTag(tagComp, SkirtTag))
                continue;

            // модифицированно Citadel: a jacket pulled to the waist no longer covers the chest.
            if (Part == ErpBodyPartType.Chest
                && Content.Shared._Arcane.ERP.Clothing.ErpJumpsuitDisplacement.IsPulledToWaist(item, entityManager))
                continue;

            // модифицированно Citadel: an open fly uncovers the groin. The anus stays covered by the pants.
            if (Part == ErpBodyPartType.Groin
                && entityManager.System<Content.Shared._Citadel.ERP.ErpJumpsuitFlySystem>().IsFlyOpen(item))
                continue;

            // модифицированно Citadel: gloves never cover an ERP body part.
            if (entityManager.TryGetComponent<ClothingComponent>(item, out var worn)
                && worn.Slots == SlotFlags.GLOVES)
                continue;

            // модифицированно Citadel: coats, jackets, and armor vests leave groin ERP open.
            // Only a hardsuit in the outer slot blocks it.
            if (Part == ErpBodyPartType.Groin
                && Content.Shared._Citadel.ERP.ErpOuterClothing.IsOuterClothing(item, entityManager)
                && !Content.Shared._Citadel.ERP.ErpOuterClothing.BlocksGroinErp(
                    item,
                    entityManager,
                    IoCManager.Resolve<IPrototypeManager>(),
                    tag))
                continue;

            if (entityManager.TryGetComponent<CondomComponent>(item, out var condom) && !condom.Full)
                continue;

            // An inserted tentacle clump occupies the slot without covering the orifice it sits in.
            if (entityManager.HasComponent<TentacleClumpComponent>(item))
                continue;

            isExposed = false;
            break;
        }

        return Inverted ? !isExposed : isExposed;
    }
}
