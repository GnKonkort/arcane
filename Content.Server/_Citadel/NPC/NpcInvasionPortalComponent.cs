using Content.Shared.Access;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// A portal that sends armed NPC squads onto the station, one wave after another, until somebody destroys it.
/// </summary>
[RegisterComponent]
public sealed partial class NpcInvasionPortalComponent : Component
{
    [DataField(required: true)]
    public List<NpcInvasionWave> Waves = new();

    /// <summary>
    /// What the arriving soldiers can open. They bring the codes with them, so nothing of this can be looted.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<AccessLevelPrototype>> Access = new();

    /// <summary>
    /// Ammo boxes that soldiers can take from the portal, each for its own caliber.
    /// </summary>
    [DataField]
    public List<EntProtoId> AmmoBoxes = new();

    /// <summary>
    /// The wave that comes next.
    /// </summary>
    [ViewVariables]
    public int Wave;

    [ViewVariables]
    public TimeSpan NextWave;

    /// <summary>
    /// Soldiers of the current wave that have not stepped out yet.
    /// </summary>
    [ViewVariables]
    public Queue<EntProtoId> Arriving = new();

    [ViewVariables]
    public TimeSpan NextArrival;

    /// <summary>
    /// The squad of the current wave.
    /// </summary>
    [ViewVariables]
    public NpcSquad? Squad;

    /// <summary>
    /// Who set up the portal. Joins the first squad.
    /// </summary>
    [ViewVariables]
    public EntityUid? OpenedBy;
}

[DataDefinition]
public sealed partial class NpcInvasionWave
{
    /// <summary>
    /// Time since the previous wave, or since the portal opened.
    /// </summary>
    [DataField]
    public TimeSpan Delay;

    [DataField(required: true)]
    public LocId Announcement;

    [DataField(required: true)]
    public List<NpcInvasionUnit> Units = new();
}

[DataDefinition]
public sealed partial class NpcInvasionUnit
{
    /// <summary>
    /// One of these is picked for every soldier.
    /// </summary>
    [DataField(required: true)]
    public List<EntProtoId> Prototypes = new();

    [DataField]
    public int Amount = 1;
}
