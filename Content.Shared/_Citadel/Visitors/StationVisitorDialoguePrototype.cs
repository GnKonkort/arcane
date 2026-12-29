using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// One visitor conversation topic and the prepared dialogues inside it.
/// </summary>
[Prototype]
public sealed partial class StationVisitorDialogueTopicPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public bool Sex;

    [DataField]
    public List<StationVisitorDialogue> Dialogues = new();
}

[DataDefinition]
public sealed partial class StationVisitorDialogue
{
    [DataField(required: true)]
    public List<string> Lines = new();
}
