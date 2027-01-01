namespace Content.Server._Citadel.NPC;

/// <summary>
/// How an armed NPC behaves in a fight. Prototypes and roles can set it; an NPC without it gets the defaults.
/// </summary>
[RegisterComponent]
public sealed partial class NpcTacticsComponent : Component
{
    /// <summary>
    /// The NPC steps back from an enemy closer than this.
    /// </summary>
    [DataField]
    public float MinRange = 5f;

    [DataField]
    public float MaxRange = 8f;

    /// <summary>
    /// The same limits for shotguns.
    /// </summary>
    [DataField]
    public float ShotgunMinRange = 2f;

    [DataField]
    public float ShotgunMaxRange = 4.5f;

    /// <summary>
    /// Share of health left at which the NPC backs away. Zero means it never does.
    /// </summary>
    [DataField]
    public float RetreatHealth = 0.35f;

    [DataField]
    public float RetreatRange = 9f;

    /// <summary>
    /// How long one retreat lasts. After it the NPC fights again and does not retreat until the pause is over.
    /// </summary>
    [DataField]
    public TimeSpan RetreatTime = TimeSpan.FromSeconds(10);

    [DataField]
    public TimeSpan RetreatPause = TimeSpan.FromSeconds(40);

    /// <summary>
    /// Shoots enemies in critical condition. Off by default, a role has to allow it.
    /// </summary>
    [DataField]
    public bool FinishDowned;

    [ViewVariables]
    public TimeSpan RetreatUntil;

    [ViewVariables]
    public TimeSpan NextRetreat;

    /// <summary>
    /// The NPC had nowhere to step back and fights hand to hand until this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan MeleeUntil;
}

/// <summary>
/// Present while an HTN plan lets <see cref="NpcTacticsSystem"/> choose where the NPC stands.
/// </summary>
[RegisterComponent]
public sealed partial class NpcPositionComponent : Component
{
    /// <summary>
    /// The enemy to keep away from. An NPC that is shooting uses its shooting target instead.
    /// </summary>
    [ViewVariables]
    public EntityUid Target;

    [ViewVariables]
    public TimeSpan NextCheck;

    [ViewVariables]
    public bool Moving;

    [ViewVariables]
    public TimeSpan MoveUntil;

    [ViewVariables]
    public TimeSpan? CorneredSince;
}
