namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Marks clothing a visitor asked the station to wash.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorLaundryComponent : Component
{
    [DataField]
    public EntityUid Visitor;

    [DataField]
    public bool Washed;
}
