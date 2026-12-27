using Content.Goobstation.Maths.FixedPoint;
using Robust.Shared.GameStates;

namespace Content.Shared._Citadel.Stains;

/// <summary>
/// Dirt and other reagents that have settled on a mob's body.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class BodyStainComponent : Component
{
    [DataField]
    public string SolutionId = "bodyStain";

    [DataField]
    public FixedPoint2 MaxVolume = FixedPoint2.New(20);

    [DataField]
    public FixedPoint2 StainVolume = 0.5f;

    /// <summary>
    /// Chance that an effect which always stains clothing also stains the body.
    /// </summary>
    [DataField]
    public float StainChance = 0.25f;

    /// <summary>
    /// Volume at which the body reaches the second dirt degree.
    /// </summary>
    [DataField]
    public FixedPoint2 Degree2Volume = FixedPoint2.New(0.5);

    /// <summary>
    /// Volume at which the body reaches the third dirt degree.
    /// </summary>
    [DataField]
    public FixedPoint2 Degree3Volume = FixedPoint2.New(1.5);
}

/// <summary>
/// Body is wet after a shower. Dries on its own.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class BodyWetComponent : Component
{
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan DryAt;
}
