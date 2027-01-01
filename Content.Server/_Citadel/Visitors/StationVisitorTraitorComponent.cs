using Content.Shared._Citadel.NPC;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The hidden role of a visitor. Nothing about the visitor changes until the role is revealed.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorTraitorComponent : Component
{
    [ViewVariables]
    public ProtoId<NpcTraitorPrototype> Role;

    [ViewVariables]
    public TimeSpan RevealAt;

    /// <summary>
    /// The guest life is over and the visitor follows its role.
    /// </summary>
    [ViewVariables]
    public bool Revealed;

    /// <summary>
    /// The role is revealed, but right now the visitor pretends to be an ordinary guest again.
    /// </summary>
    [ViewVariables]
    public bool Hidden;

    /// <summary>
    /// The visitor has shown its weapon and its side.
    /// </summary>
    [ViewVariables]
    public bool Exposed;

    /// <summary>
    /// The role still has a place to go to before the open fight.
    /// </summary>
    [ViewVariables]
    public bool HasGoal;

    /// <summary>
    /// Beacons and doors whose surroundings were already chosen for the portal.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> TriedPlaces = new();

    /// <summary>
    /// The search covers the whole station, so it is not repeated before this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextSearch;

    /// <summary>
    /// An infected visitor turns into a zombie at this time. Null while it is not ill.
    /// </summary>
    [ViewVariables]
    public TimeSpan? TurnAt;

    [ViewVariables]
    public TimeSpan NextSymptom;

    /// <summary>
    /// What a saboteur does now.
    /// </summary>
    [ViewVariables]
    public SabotageStage Sabotage;

    /// <summary>
    /// The console that the saboteur works at, and when it presses the next key.
    /// </summary>
    [ViewVariables]
    public EntityUid? Console;

    [ViewVariables]
    public TimeSpan NextClick;

    /// <summary>
    /// The long action of the goal that runs now: setting up the portal or absorbing a victim.
    /// </summary>
    [ViewVariables]
    public Content.Shared.DoAfter.DoAfter? Placing;
}
