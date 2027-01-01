using Robust.Shared.GameStates;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Visitor purpose chosen in the station beacon settings.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class StationVisitorBeaconComponent : Component
{
    [DataField, AutoNetworkedField]
    public StationVisitorBeaconPurpose Purpose = StationVisitorBeaconPurpose.None;

    /// <summary>
    /// Only shows which way the queue to the desk beacon nearby goes. Visitors never walk to it on its own.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Secondary;
}
