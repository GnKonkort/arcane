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
    int forceCallCooldownSeconds,
    int limit,
    bool limitSet,
    float rating,
    List<StationVisitorReview> reviews,
    StationVisitorLookMode lookMode,
    int looks,
    int costumes) : BoundUserInterfaceState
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
    public int Limit { get; } = limit;

    /// <summary>
    /// False when the popularity of the station decides.
    /// </summary>
    public bool LimitSet { get; } = limitSet;

    /// <summary>
    /// The average number of stars. Zero while there are no reviews.
    /// </summary>
    public float Rating { get; } = rating;
    public List<StationVisitorReview> Reviews { get; } = reviews;
    public StationVisitorLookMode LookMode { get; } = lookMode;

    /// <summary>
    /// How many characters administrators have saved.
    /// </summary>
    public int Looks { get; } = looks;

    /// <summary>
    /// How many outfits random visitors may get.
    /// </summary>
    public int Costumes { get; } = costumes;
}

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleRecallMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleForceCallMessage : BoundUserInterfaceMessage;

/// <summary>
/// Sets the most visitors at a time. Null gives the choice back to the popularity of the station.
/// </summary>
[Serializable, NetSerializable]
public sealed class StationVisitorConsoleSetLimitMessage(int? limit) : BoundUserInterfaceMessage
{
    public int? Limit { get; } = limit;
}

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleToggleBanMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleSetLookMessage(StationVisitorLookMode mode) : BoundUserInterfaceMessage
{
    public StationVisitorLookMode Mode { get; } = mode;
}

[Serializable, NetSerializable]
public sealed class StationVisitorConsoleSetSpawnMessage(StationVisitorSpawnMode mode) : BoundUserInterfaceMessage
{
    public StationVisitorSpawnMode Mode { get; } = mode;
}
