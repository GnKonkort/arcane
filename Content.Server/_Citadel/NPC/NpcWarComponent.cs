using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// The Syndicate has declared war on this station. Two squads land later, go to the nuclear bomb, and arm it.
/// </summary>
[RegisterComponent]
public sealed partial class NpcWarComponent : Component
{
    [ViewVariables]
    public TimeSpan LandAt;

    [ViewVariables]
    public bool Landed;

    /// <summary>
    /// The bomb of the station. Null when there is none, then the squads only fight.
    /// </summary>
    [ViewVariables]
    public EntityUid? Nuke;

    [ViewVariables]
    public List<NpcWarPod> Pods = new();

    /// <summary>
    /// The squads by landing zone.
    /// </summary>
    [ViewVariables]
    public Dictionary<int, NpcSquad> Squads = new();

    /// <summary>
    /// Arming the bomb, while it runs, and who does it.
    /// </summary>
    [ViewVariables]
    public Content.Shared.DoAfter.DoAfter? Arming;

    [ViewVariables]
    public TimeSpan NextArming;

    [ViewVariables]
    public TimeSpan NextBeep;
}

/// <summary>
/// A pod on its way. Its soldiers appear when it opens.
/// </summary>
public sealed class NpcWarPod
{
    [ViewVariables]
    public EntityCoordinates Place;

    [ViewVariables]
    public TimeSpan OpensAt;

    [ViewVariables]
    public int Zone;

    [ViewVariables]
    public List<EntProtoId> Units = new();
}
