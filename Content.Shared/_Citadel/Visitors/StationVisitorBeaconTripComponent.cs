namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// A visitor's current trip to a purpose beacon, and beacons that recently failed to help.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorBeaconTripComponent : Component
{
    public EntityUid? Beacon;
    public StationVisitorBeaconPurpose Purpose;
    public TimeSpan? ArrivedAt;
    public float DamageOnArrival;
    public Dictionary<EntityUid, TimeSpan> AvoidUntil = new();
    public TimeSpan NextPurposeCheck;
}
