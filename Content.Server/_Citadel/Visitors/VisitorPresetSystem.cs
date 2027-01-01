using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using Content.Server.Administration.Logs;
using Content.Shared._Citadel.Humanoid;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Database;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Robust.Shared.ContentPack;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Utility;
using YamlDotNet.RepresentationModel;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Looks and outfits for visitors that administrators have made. Each one is a file in a folder of its own among the data
/// of the server. The names of the files are made here, so a client cannot point at any other file.
/// </summary>
public sealed class VisitorPresetSystem : EntitySystem
{
    private const int MostPresets = 500;
    private const int SlugLength = 32;
    private const string Ending = ".yml";

    // Random visitors are never of these species. A saved character still may be.
    private static readonly HashSet<string> NotRandom = ["Vox"];
    private static readonly ResPath LookFolder = new("/visitor_presets/looks");
    private static readonly ResPath OutfitFolder = new("/visitor_presets/outfits");

    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ISerializationManager _serialization = default!;

    private readonly Dictionary<string, VisitorLook> _looks = new();
    private readonly Dictionary<string, VisitorOutfit> _outfits = new();

    /// <summary>
    /// Something was saved or deleted, so every open window needs the new lists.
    /// </summary>
    public event Action? Changed;

    public int LookCount => _looks.Count;

    /// <summary>
    /// Outfits that random visitors may get.
    /// </summary>
    public int CostumeCount => _outfits.Values.Count(outfit => outfit.Chance > 0);

    public override void Initialize()
    {
        Load(OutfitFolder, _outfits, (outfit, id) => outfit.Id = id);
        Load(LookFolder, _looks, (look, id) => look.Id = id);
        foreach (var (id, look) in _looks)
        {
            if (Fault(look) is not { } fault)
                continue;

            Log.Error($"visitor look {id} is left out: {fault}");
            _looks.Remove(id);
        }

        Log.Info($"visitor presets loaded: looks={_looks.Count} outfits={_outfits.Count}");
    }

    public List<VisitorLookInfo> ListLooks()
    {
        return _looks.Values
            .OrderBy(look => look.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(look => new VisitorLookInfo(look.Id, look.Title, look.Profile.Species))
            .ToList();
    }

    public List<VisitorOutfit> ListOutfits()
    {
        return _outfits.Values.OrderBy(outfit => outfit.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public bool TryGetLook(string id, [NotNullWhen(true)] out VisitorLook? look)
    {
        return _looks.TryGetValue(id, out look);
    }

    /// <summary>
    /// Chooses who arrives next: a stranger, a stranger in one of the saved outfits, or a saved character. A character with
    /// a name of its own is on the station only once.
    /// </summary>
    /// <returns>Null when everybody from the list is already here.</returns>
    public VisitorArrival? PickArrival(StationVisitorLookMode mode)
    {
        var stranger = RandomProfile();
        var costumes = _outfits.Values.Where(outfit => outfit.Chance > 0).ToList();
        if (mode == StationVisitorLookMode.Random || _looks.Count == 0 && costumes.Count == 0)
            return new VisitorArrival(stranger);

        var costume = RollCostume(costumes, stranger);
        if (mode == StationVisitorLookMode.Mixed)
        {
            return _random.Prob(0.5f) && PickLook() is { } character
                ? Arrive(character)
                : new VisitorArrival(stranger, Outfit: costume);
        }

        if (costume == null && PickLook() is { } look)
            return Arrive(look);

        // Nobody from the list is left, and then a costume does not wait for its luck.
        costume ??= costumes.Where(outfit => CanWear(outfit, stranger)).OrderBy(_ => _random.Next()).FirstOrDefault();
        return costume == null ? null : new VisitorArrival(stranger, Outfit: costume);
    }

    /// <summary>
    /// A saved character ready to arrive. The profile is a copy, so nothing done to the visitor reaches the preset.
    /// </summary>
    public VisitorArrival Arrive(VisitorLook look)
    {
        var profile = look.Profile.Clone();
        if (look.RandomName)
            profile = profile.WithName(HumanoidCharacterProfile.GetName(profile.Species, profile.Gender));
        return new VisitorArrival(profile, look, PickOutfit(look));
    }

    public HumanoidCharacterProfile RandomProfile()
    {
        var profile = HumanoidCharacterProfile.Random(NotRandom);
        if (profile.Sex != Sex.Male)
            profile.Appearance = profile.Appearance.WithFacialHairStyleName(HairStyles.DefaultFacialHairStyle);
        return profile;
    }

    private VisitorLook? PickLook()
    {
        var here = new HashSet<string>();
        var query = EntityQueryEnumerator<VisitorPresetComponent>();
        while (query.MoveNext(out _, out var preset))
        {
            here.Add(preset.Look);
        }

        var options = _looks.Values.Where(option => !here.Contains(option.Id)).ToList();
        if (options.Count == 0)
            options = _looks.Values.Where(option => option.RandomName).ToList();
        return options.Count == 0 ? null : _random.Pick(options);
    }

    /// <summary>
    /// Every outfit gets its own chance. The order is random, so the first in the list has no advantage.
    /// </summary>
    private VisitorOutfit? RollCostume(List<VisitorOutfit> costumes, HumanoidCharacterProfile profile)
    {
        return costumes
            .OrderBy(_ => _random.Next())
            .FirstOrDefault(outfit => CanWear(outfit, profile) && _random.Prob(Math.Clamp(outfit.Chance, 0, 100) / 100f));
    }

    private static bool CanWear(VisitorOutfit outfit, HumanoidCharacterProfile profile)
    {
        // A plasmaman would get its own suit instead of the costume.
        return outfit.Suits(profile.Sex)
            && (profile.Species != "Plasmaman" || outfit.Worn.GetValueOrDefault("jumpsuit", string.Empty).Contains("Envirosuit", StringComparison.Ordinal));
    }

    /// <summary>
    /// Null means the clothes of a random worker, also when the outfit has been deleted. An outfit chosen by hand is worn by
    /// anybody, and only a random one looks at the sex.
    /// </summary>
    private VisitorOutfit? PickOutfit(VisitorLook look)
    {
        if (look.Outfit != VisitorLook.AnyOutfit)
            return _outfits.GetValueOrDefault(look.Outfit);

        var options = _outfits.Values.Where(outfit => CanWear(outfit, look.Profile)).ToList();
        return options.Count == 0 ? null : _random.Pick(options);
    }

    public bool TrySave(VisitorLook look, ICommonSession user, out string message)
    {
        // The client may send anything, and the same rules as for a player character apply.
        look.Profile.EnsureValid(user, IoCManager.Instance!);
        look.Title = Shorten(look.Title, look.Profile.Name);
        if (look.Outfit is not (VisitorLook.UsualOutfit or VisitorLook.AnyOutfit) && !_outfits.ContainsKey(look.Outfit))
            look.Outfit = VisitorLook.UsualOutfit;

        if (Fault(look) is { } fault)
        {
            message = fault;
            return false;
        }

        return TryStore(LookFolder, _looks, look, look.Id, look.Title, (preset, id) => preset.Id = id, user, out message);
    }

    public bool TrySave(VisitorOutfit outfit, ICommonSession user, out string message)
    {
        outfit.Title = Shorten(outfit.Title, Loc.GetString("visitor-presets-unnamed"));
        outfit.JobTitle = Shorten(outfit.JobTitle, string.Empty);
        var slots = VisitorOutfitRules.Slots(_proto).ToDictionary(slot => slot.Name);
        outfit.Worn = outfit.Worn
            .Where(pair => slots.TryGetValue(pair.Key, out var slot)
                && _proto.TryIndex<EntityPrototype>(pair.Value, out var item)
                && VisitorOutfitRules.Fits(item, slot, _proto, _factory))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        outfit.Bag = outfit.Bag
            .Where(pair => pair.Value > 0 && _proto.TryIndex<EntityPrototype>(pair.Key, out var item) && VisitorOutfitRules.IsItem(item, _factory))
            .Take(VisitorOutfitRules.BagKinds)
            .ToDictionary(pair => pair.Key, pair => Math.Min(pair.Value, VisitorOutfitRules.BagAmount));
        outfit.Chance = Math.Clamp(outfit.Chance, 0, 100);
        outfit.Sexes.RemoveWhere(sex => !Enum.IsDefined(sex));
        return TryStore(OutfitFolder, _outfits, outfit, outfit.Id, outfit.Title, (preset, id) => preset.Id = id, user, out message);
    }

    public bool TryDelete(string id, bool outfit, ICommonSession user)
    {
        // Only known names are deleted, so the id cannot lead out of the folder.
        if (!(outfit ? _outfits.ContainsKey(id) : _looks.ContainsKey(id)))
            return false;

        try
        {
            _resources.UserData.Delete((outfit ? OutfitFolder : LookFolder) / (id + Ending));
        }
        catch (Exception e)
        {
            Log.Error($"visitor preset {id} was not deleted: {e}");
            return false;
        }

        if (outfit)
            _outfits.Remove(id);
        else
            _looks.Remove(id);

        _adminLog.Add(LogType.AdminCommands, LogImpact.Medium, $"{user} deleted the visitor {(outfit ? "outfit" : "look")} {id}");
        Changed?.Invoke();
        return true;
    }

    private bool TryStore<T>(
        ResPath folder,
        Dictionary<string, T> presets,
        T preset,
        string id,
        string title,
        Action<T, string> name,
        ICommonSession user,
        out string message) where T : notnull
    {
        if (!presets.ContainsKey(id))
        {
            if (presets.Count >= MostPresets)
            {
                message = Loc.GetString("visitor-presets-too-many");
                return false;
            }

            id = NewId(title, presets);
        }

        name(preset, id);
        try
        {
            _resources.UserData.CreateDir(folder);
            using var writer = _resources.UserData.OpenWriteText(folder / (id + Ending));
            _serialization.WriteValue(preset, alwaysWrite: true, notNullableOverride: true).Write(writer);
        }
        catch (Exception e)
        {
            Log.Error($"visitor preset {id} was not saved: {e}");
            message = Loc.GetString("visitor-presets-save-failed");
            return false;
        }

        presets[id] = preset;
        _adminLog.Add(LogType.AdminCommands, LogImpact.Medium, $"{user} saved the visitor preset {folder.Filename}/{id}");
        message = Loc.GetString("visitor-presets-saved", ("title", title));
        Changed?.Invoke();
        return true;
    }

    private void Load<T>(ResPath folder, Dictionary<string, T> presets, Action<T, string> name) where T : notnull
    {
        if (!_resources.UserData.IsDir(folder))
            return;

        foreach (var file in _resources.UserData.DirectoryEntries(folder).ToList())
        {
            if (!file.EndsWith(Ending, StringComparison.OrdinalIgnoreCase))
                continue;

            var id = file[..^Ending.Length];
            try
            {
                using var reader = _resources.UserData.OpenText(folder / file);
                var yaml = new YamlStream();
                yaml.Load(reader);
                var preset = _serialization.Read<T>(yaml.Documents[0].RootNode.ToDataNode(), notNullableOverride: true);
                name(preset, id);
                presets[id] = preset;
            }
            catch (Exception e)
            {
                // One broken file must not take the others with it.
                Log.Error($"visitor preset {folder / file} cannot be read: {e}");
            }
        }
    }

    /// <summary>
    /// Why this look cannot arrive. Files can be edited by hand, so loading asks as well.
    /// </summary>
    private string? Fault(VisitorLook look)
    {
        if (!_proto.HasIndex<SpeciesPrototype>(look.Profile.Species))
            return Loc.GetString("visitor-presets-no-species", ("species", look.Profile.Species.Id));

        return look.Profile.Age < CharacterAge.Minimum
            ? Loc.GetString("visitor-presets-too-young", ("age", CharacterAge.Minimum))
            : null;
    }

    private static string Shorten(string text, string empty)
    {
        text = text.Trim();
        if (text.Length == 0)
            text = empty;
        return text.Length > VisitorOutfitRules.TitleLength ? text[..VisitorOutfitRules.TitleLength] : text;
    }

    /// <summary>
    /// A readable file name. The number at the end keeps names apart and out of the way of reserved ones.
    /// </summary>
    private string NewId<T>(string title, Dictionary<string, T> taken)
    {
        var slug = new StringBuilder();
        foreach (var letter in title.ToLowerInvariant())
        {
            if (slug.Length >= SlugLength)
                break;

            if (char.IsLetterOrDigit(letter))
                slug.Append(letter);
            else if (slug.Length > 0 && slug[^1] != '-')
                slug.Append('-');
        }

        string id;
        do
        {
            id = $"{slug.ToString().Trim('-')}-{_random.Next(1000, 10000)}";
        }
        while (taken.ContainsKey(id));

        return id;
    }
}

/// <summary>
/// Somebody about to arrive.
/// </summary>
/// <param name="Look">The saved character, or null for a stranger.</param>
/// <param name="Outfit">Null means the clothes of a random worker.</param>
public sealed record VisitorArrival(HumanoidCharacterProfile Profile, VisitorLook? Look = null, VisitorOutfit? Outfit = null);
