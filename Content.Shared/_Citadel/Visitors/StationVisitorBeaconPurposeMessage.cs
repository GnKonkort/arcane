using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public sealed class StationVisitorBeaconPurposeMessage : BoundUserInterfaceMessage
{
    public StationVisitorBeaconPurpose Purpose;
    public bool Secondary;

    public StationVisitorBeaconPurposeMessage(StationVisitorBeaconPurpose purpose, bool secondary)
    {
        Purpose = purpose;
        Secondary = secondary;
    }
}
