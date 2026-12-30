using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Items a lodger production task may ask for.
/// </summary>
[Prototype]
public sealed partial class LodgerProductionListPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public List<EntProtoId> Items = new();
}
