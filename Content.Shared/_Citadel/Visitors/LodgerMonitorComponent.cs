using Robust.Shared.GameStates;

namespace Content.Shared._Citadel.Visitors;

public enum LodgerRoomState : byte
{
    Unlinked,
    WrongPurpose,
    Invalid,
    NoGrid,
    NoFront,
    TooSmall,
    TooLarge,
    NoBed,
    Valid,
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LodgerMonitorComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Beacon;

    [DataField, AutoNetworkedField]
    public bool Accepting = true;

    [DataField, AutoNetworkedField]
    public LodgerRoomState RoomState = LodgerRoomState.Unlinked;

    [DataField, AutoNetworkedField]
    public int TileCount;

    [DataField, AutoNetworkedField]
    public int BedCount;
}
