using System.Linq;
using Content.Shared.Clothing.Components;
using Content.Shared.Eui;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Preferences;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Which visitors arrive, set on the visitor console.
/// </summary>
[Serializable, NetSerializable]
public enum StationVisitorLookMode : byte
{
    Random,
    Presets,
    Mixed,
}

/// <summary>
/// A character made by an administrator.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class VisitorLook
{
    /// <summary>
    /// The visitor dresses like a random worker, as visitors without a preset do.
    /// </summary>
    public const string UsualOutfit = "";

    /// <summary>
    /// Any of the saved outfits.
    /// </summary>
    public const string AnyOutfit = "*";

    /// <summary>
    /// The name of the file without its ending. Only the server gives it out.
    /// </summary>
    [DataField]
    public string Id = string.Empty;

    [DataField]
    public string Title = string.Empty;

    /// <summary>
    /// A new name on every arrival instead of the name of the profile.
    /// </summary>
    [DataField]
    public bool RandomName;

    /// <summary>
    /// The id of an outfit, <see cref="UsualOutfit"/>, or <see cref="AnyOutfit"/>.
    /// </summary>
    [DataField]
    public string Outfit = UsualOutfit;

    [DataField(required: true)]
    public HumanoidCharacterProfile Profile = default!;
}

/// <summary>
/// Clothes and the contents of the bag.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class VisitorOutfit
{
    [DataField]
    public string Id = string.Empty;

    [DataField]
    public string Title = string.Empty;

    /// <summary>
    /// What stands on the card. Empty for an ordinary visitor.
    /// </summary>
    [DataField]
    public string JobTitle = string.Empty;

    /// <summary>
    /// Slot name and entity prototype.
    /// </summary>
    [DataField]
    public Dictionary<string, string> Worn = new();

    /// <summary>
    /// Entity prototype and how many of it.
    /// </summary>
    [DataField]
    public Dictionary<string, int> Bag = new();

    /// <summary>
    /// Who may get it when nobody has chosen it for a certain character. Empty means everybody.
    /// </summary>
    [DataField]
    public HashSet<Sex> Sexes = new();

    /// <summary>
    /// Percent of random visitors who arrive in it. Zero keeps it for saved characters.
    /// </summary>
    [DataField]
    public int Chance;

    public bool Suits(Sex sex)
    {
        return Sexes.Count == 0 || Sexes.Contains(sex);
    }

    public VisitorOutfit Copy()
    {
        return new VisitorOutfit
        {
            Id = Id,
            Title = Title,
            JobTitle = JobTitle,
            Worn = new Dictionary<string, string>(Worn),
            Bag = new Dictionary<string, int>(Bag),
            Sexes = new HashSet<Sex>(Sexes),
            Chance = Chance,
        };
    }
}

[Serializable, NetSerializable]
public sealed class VisitorLookInfo(string id, string title, string species)
{
    public readonly string Id = id;
    public readonly string Title = title;
    public readonly string Species = species;
}

/// <summary>
/// What can be worn where. The window shows only that, and the server checks it again.
/// </summary>
public static class VisitorOutfitRules
{
    public const int TitleLength = 48;
    public const int BagKinds = 30;
    public const int BagAmount = 20;
    private static readonly ProtoId<InventoryTemplatePrototype> Template = "human";
    private static readonly ProtoId<ItemSizePrototype> PocketSize = "Small";

    /// <summary>
    /// The slots of an ordinary body. The card is always that of a visitor, or a guest could walk in anywhere.
    /// </summary>
    public static List<SlotDefinition> Slots(IPrototypeManager proto)
    {
        return proto.Index(Template).Slots.Where(slot => slot.SlotFlags != SlotFlags.IDCARD).ToList();
    }

    public static bool IsItem(EntityPrototype item, IComponentFactory factory)
    {
        return !item.Abstract && item.TryGetComponent<ItemComponent>(out _, factory);
    }

    public static bool Fits(EntityPrototype item, SlotDefinition slot, IPrototypeManager proto, IComponentFactory factory)
    {
        if (item.Abstract || !item.TryGetComponent<ItemComponent>(out var size, factory))
            return false;

        if (item.TryGetComponent<ClothingComponent>(out var clothing, factory) && (clothing.Slots & slot.SlotFlags) != 0x0)
            return true;

        return (slot.SlotFlags & SlotFlags.POCKET) != 0x0
            && proto.TryIndex(size.Size, out var own)
            && own.Weight <= proto.Index(PocketSize).Weight;
    }
}

/// <summary>
/// Everything saved on the server. Looks are heavy, so a whole one is only sent when it is opened.
/// </summary>
[Serializable, NetSerializable]
public sealed class VisitorPresetsEuiState(List<VisitorLookInfo> looks, List<VisitorOutfit> outfits) : EuiStateBase
{
    public readonly List<VisitorLookInfo> Looks = looks;
    public readonly List<VisitorOutfit> Outfits = outfits;
}

public static class VisitorPresetsEuiMsg
{
    [Serializable, NetSerializable]
    public sealed class OpenLook(string id) : EuiMessageBase
    {
        public readonly string Id = id;
    }

    /// <summary>
    /// Goes both ways: the client saves with it, and the server answers <see cref="OpenLook"/> and a save with it.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class Look(VisitorLook preset) : EuiMessageBase
    {
        public readonly VisitorLook Preset = preset;
    }

    /// <summary>
    /// The same for an outfit.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class Outfit(VisitorOutfit preset) : EuiMessageBase
    {
        public readonly VisitorOutfit Preset = preset;
    }

    [Serializable, NetSerializable]
    public sealed class Delete(string id, bool outfit) : EuiMessageBase
    {
        public readonly string Id = id;
        public readonly bool IsOutfit = outfit;
    }

    /// <summary>
    /// Brings a visitor with this look to the administrator.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class Spawn(string id) : EuiMessageBase
    {
        public readonly string Id = id;
    }

    /// <summary>
    /// A line for the bottom of the window.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class Notice(string text, bool error) : EuiMessageBase
    {
        public readonly string Text = text;
        public readonly bool Error = error;
    }
}
