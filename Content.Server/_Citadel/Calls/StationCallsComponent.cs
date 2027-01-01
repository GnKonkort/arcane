using Content.Shared._Citadel.Calls;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Calls;

/// <summary>
/// The teams that are on this station now.
/// </summary>
[RegisterComponent, Access(typeof(StationCallSystem))]
public sealed partial class StationCallsComponent : Component
{
    [ViewVariables]
    public List<StationCall> Calls = new();
}

public sealed class StationCall
{
    public ProtoId<StationCallPrototype> Id;
    public TimeSpan Until;
    public EntityCoordinates Place;

    /// <summary>
    /// Members that still have to step out of the teleport, by their place in the prototype.
    /// </summary>
    public Queue<int> Arriving = new();
    public TimeSpan NextArrival;

    /// <summary>
    /// How many were paid for. The pilot of a mech counts together with it.
    /// </summary>
    public int Total;

    /// <summary>
    /// The flash is already there, and the member comes out of it a moment later.
    /// </summary>
    public EntityCoordinates? Opened;
    public List<EntityUid> Members = new();
}
