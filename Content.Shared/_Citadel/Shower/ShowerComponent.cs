using Content.Goobstation.Maths.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.Shower;

/// <summary>
/// A shower that pours water onto its own tile.
/// Water evaporates at about 0.3 units per second, so the pour stays below that
/// once the puddle reaches <see cref="MaxPuddleVolume"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ShowerComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool On;

    /// <summary>
    /// Water added each pour. Pure water evaporates at 0.3 u/s.
    /// </summary>
    [DataField]
    public FixedPoint2 PourAmount = FixedPoint2.New(0.45f);

    [DataField]
    public float PourInterval = 1f;

    /// <summary>
    /// Stop adding water once the puddle on this tile reaches this volume.
    /// 5 units of water dry in about 17 seconds after the shower is turned off.
    /// </summary>
    [DataField]
    public FixedPoint2 MaxPuddleVolume = FixedPoint2.New(5);

    [DataField]
    public float WashInterval = 0.5f;

    [DataField]
    public float WetDuration = 20f;

    [DataField]
    public EntProtoId WaterPrototype = "ShowerWater";

    [DataField]
    public EntProtoId SteamPrototype = "ShowerSteam";

    /// <summary>
    /// Seconds after the shower starts before the first steam cloud appears.
    /// </summary>
    [DataField]
    public float SteamDelay = 3f;

    [DataField]
    public float SteamInterval = 1.15f;

    [ViewVariables]
    public TimeSpan NextPour;

    [ViewVariables]
    public TimeSpan NextWash;

    [ViewVariables]
    public TimeSpan NextSteam;

    [ViewVariables]
    public EntityUid? WaterEffect;
}
