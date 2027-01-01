using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// A visitor that turned out to be a changeling. Between its hunts it lives as an ordinary guest.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorChangelingComponent : Component
{
    /// <summary>
    /// Until this time the changeling only pretends.
    /// </summary>
    [ViewVariables]
    public TimeSpan HideUntil;

    /// <summary>
    /// Set by a running plan that wants to hide for this long. A plan cannot end itself, so the system does it a moment later.
    /// </summary>
    [ViewVariables]
    public TimeSpan? HideFor;

    /// <summary>
    /// The victim it goes after.
    /// </summary>
    [ViewVariables]
    public EntityUid? Prey;

    /// <summary>
    /// The attack on the victim is given up at this time. Null while there is no attack.
    /// </summary>
    [ViewVariables]
    public TimeSpan? AttackUntil;

    /// <summary>
    /// The fallen victim that it is about to absorb, and how often it has tried.
    /// </summary>
    [ViewVariables]
    public EntityUid? Meal;

    [ViewVariables]
    public int MealTries;

    /// <summary>
    /// Stings already used on the victim.
    /// </summary>
    [ViewVariables]
    public HashSet<string> Stung = new();

    /// <summary>
    /// Victims that are left alone until the given time.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> Skipped = new();

    /// <summary>
    /// When an enemy was last near during an open fight.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastEnemy;

    [ViewVariables]
    public TimeSpan NextAbility;

    [ViewVariables]
    public TimeSpan NextSearch;

    /// <summary>
    /// It is dead or dying and waits to rise again.
    /// </summary>
    [ViewVariables]
    public bool Down;

    /// <summary>
    /// The side it pretends to be on.
    /// </summary>
    [ViewVariables]
    public HashSet<ProtoId<NpcFactionPrototype>> GuestFactions = new();

    /// <summary>
    /// Clothes that made room for the armor, by slot.
    /// </summary>
    [ViewVariables]
    public Dictionary<string, EntityUid> Clothes = new();
}
