namespace Content.Server._Citadel.NPC;

/// <summary>
/// The NPC fights only with melee weapons. It readies them, raises a shield, and takes a stimulant when enemies appear.
/// </summary>
[RegisterComponent]
public sealed partial class NpcBrawlerComponent : Component
{
    /// <summary>
    /// After a failed attempt to get ready the NPC fights with what it has until this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextTry;
}
