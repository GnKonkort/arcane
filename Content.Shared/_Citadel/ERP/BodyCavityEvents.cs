using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.ERP;

[ByRefEvent]
public readonly record struct ErpInteractionCompletedEvent(EntityUid User, EntityUid Target, string InteractionId);

[Serializable, NetSerializable]
public sealed partial class BodyCavityInsertDoAfterEvent : DoAfterEvent
{
    [DataField]
    public BodyCavityKind Cavity;

    public BodyCavityInsertDoAfterEvent()
    {
    }

    public BodyCavityInsertDoAfterEvent(BodyCavityKind cavity)
    {
        Cavity = cavity;
    }

    public override DoAfterEvent Clone() => this;
}
