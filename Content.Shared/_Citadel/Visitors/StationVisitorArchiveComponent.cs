using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.Enums;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Visitors stay recorded only for people who exchanged contacts with them.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorArchiveComponent : Component
{
    [DataField]
    public List<StationVisitorArchiveEntry> Entries = new();

    [DataField]
    public int NextId = 1;
}

[DataDefinition]
public sealed partial class StationVisitorArchiveEntry
{
    [DataField]
    public int Id;

    [DataField]
    public string Name = string.Empty;

    [DataField]
    public string Job = string.Empty;

    /// <summary>
    /// The saved look this visitor was made from, if any.
    /// </summary>
    [DataField]
    public string Look = string.Empty;

    [DataField]
    public string Species = "Human";

    [DataField]
    public Sex Sex = Sex.Male;

    [DataField]
    public Gender Gender = Gender.Male;

    [DataField]
    public int Age = 30;

    [DataField]
    public Color SkinColor = Color.White;

    [DataField]
    public Color EyeColor = Color.Brown;

    [DataField]
    public MarkingSet Markings = new();

    [DataField]
    public bool Horny;

    [DataField]
    public StationVisitorCharacter Character = StationVisitorCharacter.Calm;

    [DataField]
    public StationVisitorTrait Traits;

    [DataField]
    public Dictionary<string, int> Reputation = new();

    [DataField]
    public Dictionary<string, List<string>> Reasons = new();

    /// <summary>
    /// Locale keys of the life story, so a friend comes back with the same one.
    /// </summary>
    [DataField]
    public Dictionary<string, string> Facts = new();

    [DataField]
    public string Hobby = string.Empty;

    [DataField]
    public HashSet<string> Contacts = new();
}
