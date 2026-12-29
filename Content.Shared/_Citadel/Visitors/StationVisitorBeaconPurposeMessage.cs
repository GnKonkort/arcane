using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public sealed class StationVisitorBeaconPurposeMessage : BoundUserInterfaceMessage
{
    public StationVisitorBeaconPurpose Purpose;

    public StationVisitorBeaconPurposeMessage(StationVisitorBeaconPurpose purpose)
    {
        Purpose = purpose;
    }
}
