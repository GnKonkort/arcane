namespace Content.Server._Citadel.NPC;

/// <summary>
/// Timers of an NPC that handles guns. Added when the NPC first plans a gun action.
/// </summary>
[RegisterComponent]
public sealed partial class NpcCombatGunComponent : Component
{
    /// <summary>
    /// The NPC keeps its gun out until this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan AlertUntil;

    [ViewVariables]
    public TimeSpan NextAmmoSearch;

    /// <summary>
    /// When the NPC may look for guns, bodies, and portals again.
    /// </summary>
    [ViewVariables]
    public Dictionary<NpcSupplyKind, TimeSpan> NextSupplySearch = new();
}
