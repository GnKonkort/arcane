using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum LodgerMonitorUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class LodgerMonitorBuiState : BoundUserInterfaceState
{
    public LodgerRoomState RoomState;
    public bool Accepting;
    public int TileCount;
    public int BedCount;
    public int Occupied;
    public string Status = string.Empty;
    public string Beacon = string.Empty;
    public List<LodgerMonitorEntry> Lodgers = new();
    public List<string> Tasks = new();
}

[Serializable, NetSerializable]
public sealed class LodgerMonitorEntry
{
    public NetEntity Lodger;
    public string Name = string.Empty;
    public string Health = string.Empty;
    public string Lust = string.Empty;
    public string Hunger = string.Empty;
    public string Need = string.Empty;
    public List<string> Tasks = new();
}

[Serializable, NetSerializable]
public sealed class LodgerMonitorToggleMessage : BoundUserInterfaceMessage;
