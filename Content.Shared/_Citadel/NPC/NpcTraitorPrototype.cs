using Content.Shared.Humanoid.Prototypes;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.NPC;

/// <summary>
/// A hidden role that a station visitor can get on arrival.
/// </summary>
[Prototype]
public sealed partial class NpcTraitorPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// How often this role is chosen compared to the others. Zero leaves it to the admin command.
    /// </summary>
    [DataField]
    public float Weight = 1f;

    /// <summary>
    /// Limits of the time the visitor lives an ordinary life before it reveals itself.
    /// </summary>
    [DataField]
    public TimeSpan MinDelay = TimeSpan.FromMinutes(6);

    [DataField]
    public TimeSpan MaxDelay = TimeSpan.FromMinutes(14);

    /// <summary>
    /// The side of the revealed traitor. It replaces every faction the visitor had.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> Factions = new();

    /// <summary>
    /// Visitors that cannot have this role.
    /// </summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    /// <summary>
    /// Species that cannot have this role. A changeling does not hunt them either.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<SpeciesPrototype>> BlacklistSpecies = new();

    /// <summary>
    /// The visitor first walks into maintenance and sets up a portal there. Until the portal stands, or until somebody
    /// hurts the visitor, it keeps its side and its empty hands.
    /// </summary>
    [DataField]
    public bool SetsPortal;

    /// <summary>
    /// The visitor turns into a changeling. It hunts people who are alone, takes their looks, and lives as a guest in
    /// between. The factions of the role apply only while it fights openly.
    /// </summary>
    [DataField]
    public bool Changeling;

    /// <summary>
    /// The visitor carries the zombie infection. Its time starts the illness, and <see cref="SickTime"/> later it turns,
    /// unless it has been cured.
    /// </summary>
    [DataField]
    public bool Infected;

    [DataField]
    public TimeSpan SickTime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The visitor calls a Syndicate landing from the communications console and joins it later.
    /// </summary>
    [DataField]
    public bool Sabotages;

    /// <summary>
    /// Items that appear in the hands on reveal.
    /// </summary>
    [DataField]
    public List<EntProtoId> Held = new();

    /// <summary>
    /// Items that appear in the bag and pockets on reveal.
    /// </summary>
    [DataField]
    public List<EntProtoId> Stored = new();
}
