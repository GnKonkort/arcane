using System.Linq;
using Content.Client._Orion.Lobby.UI;
using Content.Client.Inventory;
using Content.Client.Lobby;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._Citadel.Visitors;

/// <summary>
/// The page with outfits: the slots of a body, the bag, and a searchable list of everything that fits.
/// </summary>
public sealed partial class VisitorPresetsWindow
{
    private const int MostShown = 200;
    private static readonly Color ChosenColor = Color.FromHex("#4C7FB8");

    private VisitorOutfit _outfit = new();
    private bool _outfitChanged;
    private List<SlotDefinition> _slots = new();

    /// <summary>
    /// The slot being filled. Null while things go into the bag.
    /// </summary>
    private SlotDefinition? _slot;
    private List<EntityPrototype>? _items;
    private readonly Dictionary<string, List<EntityPrototype>> _fitting = new();
    private List<EntityPrototype> _shown = new();
    private readonly Dictionary<Sex, Button> _sexes = new();
    private EntityUid _dummy;
    private Direction _facing = Direction.South;

    private void InitOutfits()
    {
        _slots = VisitorOutfitRules.Slots(_proto);
        _slot = _slots.Find(slot => slot.Name == "jumpsuit") ?? _slots.FirstOrDefault();
        OutfitTitle.OnTextChanged += _ => _outfitChanged |= !_filling;
        OutfitJob.OnTextChanged += _ => _outfitChanged |= !_filling;
        foreach (var sex in Enum.GetValues<Sex>())
        {
            var button = new Button { Text = Loc.GetString($"visitor-presets-sex-{sex.ToString().ToLowerInvariant()}"), ToggleMode = true, HorizontalExpand = true };
            button.OnPressed += _ => _outfitChanged = true;
            _sexes[sex] = button;
            SexRow.AddChild(button);
        }

        ChanceSlider.OnValueChanged += _ =>
        {
            _outfitChanged |= !_filling;
            ShowChance();
        };
        Search.OnTextChanged += _ => FillItems();
        NewOutfit.OnPressed += _ =>
        {
            if (MayLeave("new-outfit", _outfitChanged))
                ShowOutfit(new VisitorOutfit());
        };
        SaveOutfit.OnPressed += _ =>
        {
            var copy = _outfit.Copy();
            copy.Title = OutfitTitle.Text;
            copy.JobTitle = OutfitJob.Text;
            copy.Chance = (int) ChanceSlider.Value;

            // All and none mean the same: no limit.
            copy.Sexes = _sexes.Where(pair => pair.Value.Pressed).Select(pair => pair.Key).ToHashSet();
            if (copy.Sexes.Count == _sexes.Count)
                copy.Sexes.Clear();
            OnSaveOutfit?.Invoke(copy);
        };
        OutfitList.OnItemSelected += args =>
        {
            if (_filling || _outfits[args.ItemIndex] is var outfit && outfit.Id == _outfit.Id)
                return;

            if (MayLeave(outfit.Id, _outfitChanged))
                ShowOutfit(outfit);
            else
                FillOutfitList();
        };
        Items.OnItemSelected += args =>
        {
            if (!_filling)
                Take(_shown[args.ItemIndex].ID);
        };
        TurnLeft.OnPressed += _ => Turn(-90);
        TurnRight.OnPressed += _ => Turn(90);
        Preview.OverrideDirection = _facing;
    }

    public void ShowOutfit(VisitorOutfit outfit)
    {
        _filling = true;
        _outfit = outfit.Copy();
        OutfitTitle.Text = outfit.Title;
        OutfitJob.Text = outfit.JobTitle;
        ChanceSlider.Value = outfit.Chance;
        foreach (var (sex, button) in _sexes)
        {
            button.Pressed = outfit.Suits(sex);
        }

        ShowChance();
        _filling = false;
        _outfitChanged = false;
        _leaving = null;
        FillOutfitList();
        FillRows();
        FillItems();
        RefreshPreview();
        RefreshButtons();
    }

    private void ShowChance()
    {
        var chance = (int) ChanceSlider.Value;
        ChanceLabel.Text = Loc.GetString(chance == 0 ? "visitor-presets-chance-none" : "visitor-presets-chance", ("chance", chance));
    }

    private void FillOutfitList()
    {
        OutfitCount.Text = Loc.GetString("visitor-presets-count", ("count", _outfits.Count));
        Fill(OutfitList, _outfits.Select(outfit => (outfit.Id, outfit.Title)), _outfit.Id);
    }

    private void Turn(float degrees)
    {
        _facing = (_facing.ToAngle() + Angle.FromDegrees(degrees)).GetCardinalDir();
        Preview.OverrideDirection = _facing;
    }

    private void Take(string id)
    {
        if (_slot != null)
        {
            _outfit.Worn[_slot.Name] = id;
            RefreshPreview();
        }
        else if (_outfit.Bag.Count >= VisitorOutfitRules.BagKinds && !_outfit.Bag.ContainsKey(id))
        {
            ShowNotice(Loc.GetString("visitor-presets-bag-full"), true);
        }
        else
        {
            _outfit.Bag[id] = Math.Min(_outfit.Bag.GetValueOrDefault(id) + 1, VisitorOutfitRules.BagAmount);

            // The same thing may be wanted again at once.
            _filling = true;
            Items.ClearSelected();
            _filling = false;
        }

        _outfitChanged = true;
        FillRows();
    }

    private void FillRows()
    {
        SlotRows.RemoveAllChildren();
        foreach (var slot in _slots)
        {
            var worn = _outfit.Worn.GetValueOrDefault(slot.Name);
            var row = Row(Loc.GetString($"visitor-presets-slot-{slot.Name.ToLowerInvariant()}"), worn == null ? "—" : NameOf(worn), slot == _slot, () =>
            {
                _slot = slot;
                FillRows();
                FillItems();
            });
            if (worn != null)
            {
                row.AddChild(Small("×", () =>
                {
                    _outfit.Worn.Remove(slot.Name);
                    _outfitChanged = true;
                    FillRows();
                    RefreshPreview();
                }));
            }

            SlotRows.AddChild(row);
        }

        BagRows.RemoveAllChildren();
        BagRows.AddChild(Row(Loc.GetString("visitor-presets-bag"), Loc.GetString("visitor-presets-bag-count", ("count", _outfit.Bag.Values.Sum())), _slot == null, () =>
        {
            _slot = null;
            FillRows();
            FillItems();
        }));
        foreach (var (id, amount) in _outfit.Bag.OrderBy(pair => NameOf(pair.Key)))
        {
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, HorizontalExpand = true, SeparationOverride = 4, Margin = new Thickness(16, 0, 0, 0) };
            row.AddChild(new Label { Text = NameOf(id), HorizontalExpand = true, ClipText = true, ToolTip = id });
            row.AddChild(Small("−", () => ChangeAmount(id, -1)));
            row.AddChild(new Label { Text = amount.ToString(), MinWidth = 24, Align = Label.AlignMode.Center });
            row.AddChild(Small("+", () => ChangeAmount(id, 1)));
            row.AddChild(Small("×", () => ChangeAmount(id, -amount)));
            BagRows.AddChild(row);
        }
    }

    private void ChangeAmount(string id, int change)
    {
        var amount = Math.Min(_outfit.Bag.GetValueOrDefault(id) + change, VisitorOutfitRules.BagAmount);
        if (amount <= 0)
            _outfit.Bag.Remove(id);
        else
            _outfit.Bag[id] = amount;
        _outfitChanged = true;
        FillRows();
    }

    private static BoxContainer Row(string name, string value, bool chosen, Action act)
    {
        var button = new Button { HorizontalExpand = true };
        if (chosen)
            button.ModulateSelfOverride = ChosenColor;
        var line = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, HorizontalExpand = true, SeparationOverride = 8 };
        line.AddChild(new Label { Text = name, MinWidth = 130 });
        line.AddChild(new Label { Text = value, HorizontalExpand = true, ClipText = true });
        button.AddChild(line);
        button.OnPressed += _ => act();
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, HorizontalExpand = true, SeparationOverride = 4 };
        row.AddChild(button);
        return row;
    }

    private static Button Small(string text, Action act)
    {
        var button = new Button { Text = text, MinWidth = 30 };
        button.OnPressed += _ => act();
        return button;
    }

    private string NameOf(string id)
    {
        return _proto.TryIndex<EntityPrototype>(id, out var item) ? item.Name : id;
    }

    /// <summary>
    /// Everything that fits the chosen slot and the search. Only the beginning of a long list is shown.
    /// </summary>
    private void FillItems()
    {
        PickLabel.Text = _slot == null
            ? Loc.GetString("visitor-presets-pick-bag")
            : Loc.GetString($"visitor-presets-slot-{_slot.Name.ToLowerInvariant()}");
        var words = Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = Fitting().Where(item => words.All(word => Matches(item, word))).ToList();
        _shown = found.Take(MostShown).ToList();

        _filling = true;
        Items.Clear();
        var sprites = _entities.System<SpriteSystem>();
        var worn = _slot == null ? null : _outfit.Worn.GetValueOrDefault(_slot.Name);
        foreach (var item in _shown)
        {
            var entry = Items.AddItem(item.EditorSuffix is { Length: > 0 } suffix ? $"{item.Name} [{suffix}]" : item.Name, sprites.GetPrototypeIcon(item.ID).Default);
            entry.TooltipText = item.ID;
            if (item.ID == worn)
                entry.Selected = true;
        }

        _filling = false;
        FoundLabel.Text = Loc.GetString(found.Count > MostShown ? "visitor-presets-found-many" : "visitor-presets-found", ("count", found.Count), ("shown", _shown.Count));
    }

    private static bool Matches(EntityPrototype item, string word)
    {
        return item.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || item.ID.Contains(word, StringComparison.OrdinalIgnoreCase);
    }

    private List<EntityPrototype> Fitting()
    {
        _items ??= _proto.EnumeratePrototypes<EntityPrototype>()
            .Where(item => !item.HideSpawnMenu && VisitorOutfitRules.IsItem(item, _factory))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (_slot is not { } slot)
            return _items;

        if (!_fitting.TryGetValue(slot.Name, out var list))
            _fitting[slot.Name] = list = _items.Where(item => VisitorOutfitRules.Fits(item, slot, _proto, _factory)).ToList();
        return list;
    }

    private void RefreshPreview()
    {
        _entities.DeleteEntity(_dummy);
        var profile = _editor.Profile ?? HumanoidCharacterProfile.DefaultWithSpecies();
        _dummy = _userInterface.GetUIController<LobbyUIController>().LoadProfileEntity(profile, null, ClothingDisplayMode.HideAll);
        var inventory = _entities.System<ClientInventorySystem>();
        foreach (var slot in _slots)
        {
            if (!_outfit.Worn.TryGetValue(slot.Name, out var id) || !_proto.HasIndex<EntityPrototype>(id))
                continue;

            var item = _entities.SpawnEntity(id, MapCoordinates.Nullspace);
            try
            {
                if (!inventory.TryEquip(_dummy, item, slot.Name, true, true))
                    _entities.DeleteEntity(item);
            }
            catch (Exception e)
            {
                // Some things expect a real body. The preview does without them.
                _logs.GetSawmill("visitor.presets").Warning($"cannot preview {id}: {e.Message}");
                _entities.DeleteEntity(item);
            }
        }

        Preview.SetEntity(_dummy);
    }
}
