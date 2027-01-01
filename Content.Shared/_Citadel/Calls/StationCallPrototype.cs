using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.Calls;

/// <summary>
/// Somebody the station can pay for on the communications console. The team arrives by teleport and leaves the same way.
/// </summary>
[Prototype]
public sealed partial class StationCallPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public LocId Description;

    [DataField(required: true)]
    public int Price;

    /// <summary>
    /// How long the team stays.
    /// </summary>
    [DataField(required: true)]
    public TimeSpan Duration;

    /// <summary>
    /// The place in the list.
    /// </summary>
    [DataField]
    public int Order;

    /// <summary>
    /// Fighters that roam the station as one squad. The first one leads.
    /// </summary>
    [DataField]
    public List<EntProtoId> Squad = new();

    /// <summary>
    /// Peaceful workers. They are made like visitors: each has a random body, a name, and can talk.
    /// </summary>
    [DataField]
    public StationCallWork? Work;
}

[DataDefinition]
public sealed partial class StationCallWork
{
    [DataField(required: true)]
    public StationCallRole Role;

    [DataField]
    public int Count = 1;

    /// <summary>
    /// What stands on the card and in the talk window.
    /// </summary>
    [DataField(required: true)]
    public LocId Title;

    [DataField(required: true)]
    public ProtoId<StartingGearPrototype> Gear;

    /// <summary>
    /// Another outfit for women, if there is one.
    /// </summary>
    [DataField]
    public ProtoId<StartingGearPrototype>? GearFemale;

    [DataField]
    public bool OnlyWomen;

    /// <summary>
    /// Somebody everyone knows. Without it every worker has a name of its own.
    /// </summary>
    [DataField]
    public LocId? Name;

    /// <summary>
    /// Opens every door without any card, so there is nothing to steal from the body.
    /// </summary>
    [DataField]
    public bool FullAccess;
}

public enum StationCallRole : byte
{
    Pizza,
    Santa,
    Janitor,
    Maid,
    Paramedic,
}
