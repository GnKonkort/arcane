using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum PrisonMonitorUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class PrisonMonitorBuiState : BoundUserInterfaceState
{
    public string Status = string.Empty;
    public string Beacon = string.Empty;

    /// <summary>
    /// A breach, vacuum, or fire. Empty when all is quiet.
    /// </summary>
    public string Alarm = string.Empty;
    public bool Perma;
    public int TileCount;
    public int BedCount;
    public int Money;

    /// <summary>
    /// What the prisoners bring in five minutes as things stand now.
    /// </summary>
    public int Income;
    public List<PrisonMonitorEntry> Prisoners = new();
}

[Serializable, NetSerializable]
public sealed class PrisonMonitorEntry
{
    public NetEntity Prisoner;
    public string Name = string.Empty;

    /// <summary>
    /// A short note for the list: the time left, or that the prisoner is on the run.
    /// </summary>
    public string Note = string.Empty;
    public bool Trouble;
    public List<string> Lines = new();
}

/// <summary>
/// Takes the earned money out of the screen.
/// </summary>
[Serializable, NetSerializable]
public sealed class PrisonMonitorWithdrawMessage : BoundUserInterfaceMessage;

/// <summary>
/// Accepts the walls as they are now, so a rebuilt brig does not count as breached.
/// </summary>
[Serializable, NetSerializable]
public sealed class PrisonMonitorRescanMessage : BoundUserInterfaceMessage;
