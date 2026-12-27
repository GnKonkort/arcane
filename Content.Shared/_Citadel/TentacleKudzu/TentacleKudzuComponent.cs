namespace Content.Shared._Citadel.TentacleKudzu;

/// <summary>
/// Marks a kudzu tile as tentacle growth that slows, drains stamina, and grabs downed people.
/// </summary>
[RegisterComponent]
public sealed partial class TentacleKudzuComponent : Component
{
    [DataField]
    public float StaminaDamageMin = 50f;

    [DataField]
    public float StaminaDamageMax = 100f;

    [DataField]
    public float StaminaCap = 100f;

    [DataField]
    public float StaminaChance = 0.28f;

    [DataField]
    public TimeSpan KnockdownDuration = TimeSpan.FromSeconds(4);

    [DataField]
    public TimeSpan GrabCooldown = TimeSpan.FromSeconds(7);

    [DataField]
    public float ClumpChance = 0.25f;

    [DataField]
    public string ClumpPrototype = "TentacleClump";

    /// <summary>
    /// Panel interactions the tentacles use, in the order they are considered.
    /// One is picked at random from those whose target requirements pass.
    /// </summary>
    [DataField]
    public List<string> Interactions = new()
    {
        "HairFaceFuck",
        "CockPussyFuck",
        "AnusFuck",
    };
}
