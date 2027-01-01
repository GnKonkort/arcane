namespace Content.Shared._Citadel.NPC;

/// <summary>
/// This NPC does not know which players are enemies. It attacks a player from a hostile faction only when that player
/// is in <see cref="Guilty"/>. Other NPCs and beasts are judged by their faction as usual.
/// </summary>
[RegisterComponent]
public sealed partial class SelectiveHostilityComponent : Component
{
    [ViewVariables]
    public HashSet<EntityUid> Guilty = new();
}
