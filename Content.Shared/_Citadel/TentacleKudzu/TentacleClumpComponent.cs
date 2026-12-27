namespace Content.Shared._Citadel.TentacleKudzu;

/// <summary>
/// A tentacle knot worn in the groin or plug slot.
/// It slowly raises arousal and sometimes uses a matching panel interaction.
/// </summary>
[RegisterComponent]
public sealed partial class TentacleClumpComponent : Component
{
    /// <summary>
    /// Passive arousal gained per second while worn, until <see cref="ArousalCap"/>.
    /// </summary>
    [DataField]
    public float PassiveRate = 2f;

    [DataField]
    public float ArousalCap = 90f;

    [DataField]
    public float InteractChance = 0.22f;

    [DataField]
    public TimeSpan InteractCooldown = TimeSpan.FromSeconds(6);

    [DataField]
    public List<string> GroinInteractions = new()
    {
        "PussyFingering",
        "PussyTailFuck",
    };

    [DataField]
    public List<string> AnusInteractions = new()
    {
        "AnalFingering2",
        "AnusTailFuck",
        "AnusFingering",
    };

    [ViewVariables]
    public EntityUid? Wearer;

    [ViewVariables]
    public TimeSpan NextInteract;
}
