using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum StationVisitorUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class StationVisitorBuiState(
    string visitorName,
    string job,
    string dialog,
    bool needKnown,
    bool following,
    bool completed) : BoundUserInterfaceState
{
    public string VisitorName { get; } = visitorName;
    public string Job { get; } = job;
    public string Dialog { get; } = dialog;
    public bool NeedKnown { get; } = needKnown;
    public bool Following { get; } = following;
    public bool Completed { get; } = completed;
}

[Serializable, NetSerializable]
public sealed class StationVisitorAskMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorFollowMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorStopFollowMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorLeaveMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class StationVisitorTalkMessage : BoundUserInterfaceMessage;
