using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum StationVisitorConsoleUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleBuiState(
    int currentVisitors,
    int totalVisitors,
    int successfulServices,
    int popularity,
    int currentPay,
    int totalPaid,
    bool arrivalsBlocked,
    StationVisitorSpawnMode spawnMode,
    int forceCallCooldownSeconds) : BoundUserInterfaceState
{
    public int CurrentVisitors { get; } = currentVisitors;
    public int TotalVisitors { get; } = totalVisitors;
    public int SuccessfulServices { get; } = successfulServices;
    public int Popularity { get; } = popularity;
    public int CurrentPay { get; } = currentPay;
    public int TotalPaid { get; } = totalPaid;
    public bool ArrivalsBlocked { get; } = arrivalsBlocked;
    public StationVisitorSpawnMode SpawnMode { get; } = spawnMode;
    public int ForceCallCooldownSeconds { get; } = forceCallCooldownSeconds;
}

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleRecallMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleForceCallMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleToggleBanMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleSetSpawnMessage(StationVisitorSpawnMode mode) : BoundUserInterfaceMessage
{
    public StationVisitorSpawnMode Mode { get; } = mode;
}
