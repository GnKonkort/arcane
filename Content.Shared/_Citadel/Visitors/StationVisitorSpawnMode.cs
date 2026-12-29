using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum StationVisitorSpawnMode : byte
{
    Arrivals,
    Cryo,
    Both,
}
