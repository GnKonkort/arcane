using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// What visitors may use a station beacon for. None keeps the old beacon behavior.
/// </summary>
[Serializable, NetSerializable]
public enum StationVisitorBeaconPurpose : byte
{
    None,
    HopDesk,
    RndDesk,
    Cafeteria,
    Bar,
    Library,
    Medical,
    Dorm,
    Service,
    Corridor,
    Shower,
    CargoDesk,
    Cell,
    PermaBrig,
}
